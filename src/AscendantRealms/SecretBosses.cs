using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Every dungeon, raid and outdoor zone hides one secret boss. Something the player does during one visit calls it; the zone
    // journal only gives a hint until it has been found. It takes over one of the zone's own strongest enemies, so its
    // respawn and a co-op party's view of it work as usual. It fights with boss moves and carries the zone's relic.
    internal static class SecretBosses
    {
        internal enum Call { Champions, Bosses, Massacre, Ritual, Warlord, Night, Vow }

        internal sealed class Secret
        {
            internal readonly string Name, Title, Relic;
            internal readonly Call Call;
            internal Secret(string name, string title, string relic, Call call) { Name = name; Title = title; Relic = relic; Call = call; }
            internal string Full => $"{Name}, {Title}";
        }

        internal const int ChampionsNeeded = 3, MassacreKills = 25, NightKills = 15;
        internal const float MassacreMinutes = 5f, Health = 5f, SpawnedHealth = 1.6f, Damage = 1.35f, Experience = 8f, RelicAgain = .5f;

        // The names of relics are saved nowhere; the zone in the item ID decides them.
        private static readonly Dictionary<string, Secret> All = new Dictionary<string, Secret>(StringComparer.Ordinal)
        {
            ["Tutorial"] = new Secret("Ossric", "the First Buried", "Ossric's Burial", Call.Massacre),
            ["Bonepits"] = new Secret("Marrowmaw", "the Pit's Hunger", "Marrowmaw's", Call.Champions),
            ["Krakengard"] = new Secret("Admiral Vessek", "the Drowned Command", "Vessek's Drowned", Call.Bosses),
            ["Underspine"] = new Secret("Skarn", "the Hollow King", "Skarn's Hollow", Call.Massacre),
            ["Undercity"] = new Secret("The Vintner", "Keeper of the Last Cask", "The Vintner's", Call.Champions),
            ["Elderstone"] = new Secret("Grindhelm", "the Buried Foreman", "Grindhelm's", Call.Bosses),
            ["Glowmere"] = new Secret("Lumira", "the Light Below", "Lumira's Glowing", Call.Champions),
            ["Rockshade"] = new Secret("Warden Tolvar", "the Unrelieved", "Tolvar's", Call.Massacre),
            ["VitheosEnd"] = new Secret("Ser Aldemar", "the Oathless", "Aldemar's Oathless", Call.Bosses),
            ["Abyssal"] = new Secret("Thalassar", "the Lightless Deep", "Thalassar's", Call.Champions),
            ["Braxonia"] = new Secret("Emperor Kazhul", "the Fallen Sun", "Kazhul's Imperial", Call.Bosses),
            ["PrielPlateau"] = new Secret("Ysolde", "the Frozen Cascade", "Ysolde's", Call.Massacre),
            ["Jaws"] = new Secret("Nessith", "Tongue of Sivakaya", "Nessith's Venomous", Call.Champions),
            ["BloomingSepulcher"] = new Secret("Mother Thorn", "the Grave in Bloom", "Mother Thorn's", Call.Massacre),
            ["ShiveringTomb"] = new Secret("Halvard", "the Unthawed", "Halvard's Frostbound", Call.Bosses),
            ["ShiveringTomb2"] = new Secret("Eirwyn", "the Cold Beneath", "Eirwyn's", Call.Champions),
            ["DuskenPortal"] = new Secret("Umbriel", "Who Waits Between", "Umbriel's", Call.Bosses),
            ["FernallaPortal"] = new Secret("Briarheart", "the Uninvited Spring", "Briarheart's", Call.Bosses),
            ["RipperPortal"] = new Secret("Morpheon", "the Waking Dream", "Morpheon's", Call.Bosses),
            ["StowawayPortal"] = new Secret("Brother Cael", "the Secluded", "Cael's Secluded", Call.Bosses),
            ["Stowaway"] = new Secret("Old Barnacle", "Terror of the Step", "Old Barnacle's", Call.Night),
            ["SaltedStrand"] = new Secret("Captain Morwen", "the Tide's Debt", "Morwen's Salted", Call.Ritual),
            ["Vitheo"] = new Secret("Garrick", "the Deserter", "Garrick's", Call.Warlord),
            ["FernallaField"] = new Secret("Eldergrove", "the Walking Orchard", "Eldergrove's", Call.Ritual),
            ["Rottenfoot"] = new Secret("Grubmother", "Queen of the Mire", "The Grubmother's", Call.Night),
            ["Braxonian"] = new Secret("Sekhara", "the Buried Sun", "Sekhara's Sunbaked", Call.Warlord),
            ["Silkengrass"] = new Secret("Arachne Vell", "the Silken Death", "Vell's Silken", Call.Champions),
            ["Loomingwood"] = new Secret("The Hollow Stag", "Lord of the Dark Wood", "The Hollow Stag's", Call.Night),
            ["Duskenlight"] = new Secret("Isolde", "the Last Lighthouse", "Isolde's", Call.Ritual),
            ["Windwashed"] = new Secret("Skirra", "the Howling Gale", "Skirra's", Call.Champions),
            ["Blight"] = new Secret("Pestilarch Ruun", "the First Infected", "Ruun's Blighted", Call.Ritual),
            ["Malaroth"] = new Secret("Vharoxis", "the Broodfather", "Vharoxis's", Call.Champions),
            ["Soluna"] = new Secret("Nyx", "the Moon's Shadow", "Nyx's Moonlit", Call.Night),
            ["Ripper"] = new Secret("Jackdaw", "the Smiling Knife", "Jackdaw's", Call.Warlord),
            ["Azynthi"] = new Secret("Seraphel", "the Broken Petal", "Seraphel's", Call.Ritual),
            ["ShiveringStep"] = new Secret("Bjarnhild", "the White Hunt", "Bjarnhild's", Call.Warlord),
            ["Willowwatch"] = new Secret("Tangleroot", "the Old Watcher", "Tangleroot's", Call.Champions),
            ["Brake"] = new Secret("Puck Thistlewick", "the Unkind Jest", "Thistlewick's", Call.Night),
            ["PlaneOfFernalla"] = new Secret("Sylvaine", "the Withered Handmaiden", "Sylvaine's Withered", Call.Champions),
            ["PlaneOfSoluna"] = new Secret("Noctelle", "the Eclipsed Choir", "Noctelle's Eclipsed", Call.Vow),
            ["PlaneOfBrax"] = new Secret("Tephros", "the Fifth Element", "Tephros's Primal", Call.Champions),
            ["PlaneOfVitheo"] = new Secret("Marshal Corvane", "the Unforgiven", "Corvane's Unforgiven", Call.Vow)
        };

        private static int scene, champions, night, called;
        private static bool wanted, told, hooked, owner = true;
        private static float ownerAt, checkAt, appearAt, blockedAt;
        private static readonly Queue<float> kills = new Queue<float>();
        private static (NPC Npc, float Until)? made;
        private static int madeHealth;
        private static float madeSteady;

        internal static IEnumerable<string> Scenes => All.Keys;
        internal static Secret In(string zone) => zone != null && All.TryGetValue(zone, out var secret) ? secret : null;
        internal static bool Called => called == scene && scene != 0;

        // The vague hint, and what it meant.
        internal static string Hint(Call call) => call switch
        {
            Call.Champions => "It sends its champions first. When enough of them fall in one visit, it comes itself.",
            Call.Bosses => "It answers to no one here. When every other master of this place is dead, it will claim the throne.",
            Call.Massacre => "It can smell blood. Spill a great deal of it quickly, and it will wake.",
            Call.Ritual => "Dark rituals are sung for it. Silence one, and it will ask who dared.",
            Call.Warlord => "The warlords who roam here swear to it. Kill one, and it will want an answer.",
            Call.Vow => "It heeds only those who keep their word. Swear an oath here, and see it through to the end.",
            _ => "It sleeps by day. Those who hunt here after dark are hunted in turn."
        };

        internal static string Explain(Call call) => call switch
        {
            Call.Champions => $"Defeat {ChampionsNeeded} champions in one visit.",
            Call.Bosses => "Defeat every boss in one visit.",
            Call.Massacre => $"Defeat {MassacreKills} enemies within {MassacreMinutes:0} minutes.",
            Call.Ritual => "Stop a dark ritual.",
            Call.Warlord => "Defeat a roaming warlord.",
            Call.Vow => "Defeat the last boss with a raid vow sworn.",
            _ => $"Defeat {NightKills} enemies between 8 PM and 6 AM in one visit."
        };

        private static bool IsNight => GameData.Time != null && (GameData.Time.hour >= 20 || GameData.Time.hour < 6);

        internal static void Reset()
        {
            champions = night = 0;
            blockedAt = 0f;
            wanted = told = false;
            called = 0;
            kills.Clear();
            made = null;
        }

        internal static void Tick()
        {
            if (!hooked)
            {
                hooked = true;
                ZoneEvents.Finished += (kind, outcome, paid) =>
                {
                    if (outcome != ZoneEvents.Outcome.Won) return;
                    Met(kind == ZoneEvents.Kind.Ritual ? Call.Ritual : kind == ZoneEvents.Kind.Warlord ? Call.Warlord : (Call?)null);
                };
            }
            var active = SceneManager.GetActiveScene();
            var player = GameData.PlayerStats;
            if (player?.Myself == null || GameData.Zoning || GameData.InCharSelect || In(active.name) == null)
            {
                if (scene != 0) { Reset(); scene = 0; }
                return;
            }
            if (scene != active.handle) { Reset(); scene = active.handle; }
            if (Time.unscaledTime >= ownerAt)
            {
                ownerAt = Time.unscaledTime + 1f;
                owner = !CoopInvites.Running || CoopDifficulty.CheckZoneOwner();
            }
            if (made != null) Prepare(active.name);
            if (!wanted || Called || !owner || Time.time < checkAt || Time.time < appearAt) return;
            checkAt = Time.time + 1f;
            // Never into the middle of another fight. The game also counts enemies that chase from afar or cannot reach the
            // player, so after a while only the ones close by matter.
            if (!GameData.InCombat) blockedAt = 0f;
            else if (blockedAt == 0f) blockedAt = Time.time;
            if (!player.Myself.Alive || GameData.InCombat && (Time.time - blockedAt < 15f || FightNear(active, player.Myself))) return;
            if (!Summon(active, player) && !told)
            {
                told = true;
                UpdateSocialLog.LogAdd("You are being watched. Whatever it is, it waits for something living to come back here.", "yellow");
            }
        }

        private static bool FightNear(Scene active, Character player) => UnityEngine.Object.FindObjectsOfType<NPC>().Any(npc =>
            npc.gameObject.scene == active && npc.CurrentAggroTarget != null && DungeonClear.Combatant(npc)
            && npc.GetComponent<Character>()?.Alive == true && Vector3.Distance(npc.transform.position, player.transform.position) < 25f);

        // One step of the zone's condition was done.
        private static void Met(Call? call)
        {
            if (call == null || wanted || scene == 0 || In(SceneManager.GetActiveScene().name)?.Call != call) return;
            wanted = true;
            appearAt = Time.time + 4f;
            if (owner) UpdateSocialLog.LogAdd("Something stirs. You have its attention.", "yellow");
        }

        // Called for every enemy killed, in the game that made its corpse.
        internal static void ObserveKill(Character defeated)
        {
            var me = GameData.PlayerStats?.Myself;
            if (defeated == null || me == null || scene == 0 || !DungeonClear.Combatant(defeated.MyNPC) || defeated.gameObject.scene.handle != scene
                || Vector3.Distance(defeated.transform.position, me.transform.position) > 60f || Champions.IsSecret(defeated)) return;
            if (Champions.IsChampion(defeated) && ++champions >= ChampionsNeeded) Met(Call.Champions);
            if (IsNight && ++night >= NightKills) Met(Call.Night);
            kills.Enqueue(Time.time);
            while (kills.Count > 0 && Time.time - kills.Peek() > MassacreMinutes * 60f) kills.Dequeue();
            if (kills.Count >= MassacreKills) Met(Call.Massacre);
            if (DungeonClear.BossesDone(SceneManager.GetActiveScene().name)) Met(Call.Bosses);
        }

        internal static void VowsKept() => Met(Call.Vow);

        // For the live test.
        internal static void CallNow(bool fromNothing) { Reset(); wanted = true; appearAt = checkAt = 0f; alone = fromNothing; }
        private static bool alone;

        private static bool Summon(Scene active, Stats player)
        {
            if (!Place(player.Myself.transform.position, out var at)) return false;
            // One of the strongest ordinary enemies becomes it.
            var pool = ZoneEvents.Recruits(active.name, player);
            if (pool.Count > 0 && !alone)
            {
                int strongest = pool.Max(npc => npc.GetComponent<Stats>().Level);
                var great = pool.Where(npc => npc.GetComponent<Stats>().Level >= strongest - 1)
                    .OrderByDescending(npc => npc.GetComponent<Stats>().CurrentMaxHP).Take(3).ToArray();
                var chosen = great[UnityEngine.Random.Range(0, great.Length)];
                var agent = chosen.GetComponent<NavMeshAgent>();
                if (agent == null || !agent.enabled || !agent.Warp(at)) chosen.transform.position = at;
                ZoneEvents.StayAt(chosen, at);
                Appear(chosen.GetComponent<Character>(), active.name, Health);
                return true;
            }
            // Nobody is left alive. New enemies cannot be shared with a co-op party, so there it waits for the first respawn.
            if (CoopInvites.Running) return false;
            var prefab = Vessel(active);
            if (prefab == null) return false;
            var npc = UnityEngine.Object.Instantiate(prefab, at, Quaternion.LookRotation(Vector3.ProjectOnPlane(player.Myself.transform.position - at, Vector3.up) + .01f * Vector3.forward)).GetComponent<NPC>();
            if (npc == null) return false;
            npc.InitNewNPC(new List<Transform>());
            NPCTable.LiveNPCs?.Add(npc);
            made = (npc, Time.time + 8f);
            madeHealth = 0;
            called = scene;
            return true;
        }

        // An enemy made from nothing needs a moment before the game has set it up.
        private static void Prepare(string zone)
        {
            var (npc, until) = made.Value;
            var character = npc != null ? npc.GetComponent<Character>() : null;
            if (character == null || Time.time > until) { made = null; called = 0; return; }
            if (character.MyNPC == null || character.MyStats == null || character.MyStats.CurrentMaxHP <= 0 || npc.NamePlate == null) return;
            // Its health changes while the game and the Heroic Tier set it up: wait until it stays the same.
            if (character.MyStats.CurrentMaxHP != madeHealth) { madeHealth = character.MyStats.CurrentMaxHP; madeSteady = Time.time + 1f; }
            if (Time.time < madeSteady) return;
            made = null;
            Appear(character, zone, DungeonClear.Boss(npc, zone) ? SpawnedHealth : Health);
        }

        private static GameObject Vessel(Scene active)
        {
            var choices = SpawnPointManager.SpawnPointsInScene.Where(spawn => spawn != null && spawn.gameObject.scene == active && spawn.isActiveAndEnabled)
                .SelectMany(spawn => spawn.CommonSpawns ?? new List<GameObject>()).Where(prefab => prefab != null).Distinct()
                .Select(prefab => (Prefab: prefab, Npc: prefab.GetComponent<NPC>(), Character: prefab.GetComponent<Character>(), Stats: prefab.GetComponent<Stats>()))
                .Where(entry => entry.Npc != null && entry.Character != null && entry.Stats != null && DungeonClear.Combatant(entry.Npc)
                    && entry.Character.QuestCompleteOnDeath == null && entry.Character.SpawnOnDeath == null && string.IsNullOrEmpty(entry.Npc.SetAchievementOnDefeat)
                    && (!entry.Npc.GroupEncounter || DungeonClear.IsRaid(active.name)) && !entry.Character.Invulnerable && entry.Prefab.GetComponent<NPCInvuln>() == null).ToArray();
            if (choices.Length == 0) return null;
            return choices.OrderBy(entry => DungeonClear.Boss(entry.Npc, active.name) ? 1 : 0).ThenByDescending(entry => entry.Stats.Level).First().Prefab;
        }

        private static void Appear(Character character, string zone, float health)
        {
            called = scene;
            var pair = new[] { Champions.Trait.Vampiric, Champions.Trait.Frenzied, Champions.Trait.Warded };
            int skipped = UnityEngine.Random.Range(0, pair.Length);
            Champions.Demote(character);
            Champions.Promote(character, pair.Where((_, i) => i != skipped).Aggregate(Champions.Trait.Secret, (sum, trait) => sum | trait), health);
            var secret = In(zone);
            KeystoneVisuals.GroundPulse(character.transform.position, Champions.SecretColor, 5f, KeystoneParticles.Motion.Impact);
            TierBossMechanics.Announce($"{secret.Full}, has found you!", Champions.SecretColor);
            UpdateSocialLog.LogAdd($"Secret boss: {secret.Full}, steps out of the shadows nearby.", "yellow");
        }

        // Close enough to see, far enough to prepare, and not on a way out of the zone.
        internal static bool Place(Vector3 from, out Vector3 at)
        {
            at = default;
            if (!NavMesh.SamplePosition(from, out var start, 4f, NavMesh.AllAreas)) return false;
            var exits = UnityEngine.Object.FindObjectsOfType<Zoneline>().SelectMany(exit => exit.GetComponentsInChildren<Collider>()).ToArray();
            foreach (float reach in new[] { 22f, 18f, 27f, 14f, 34f })
            {
                float turn = UnityEngine.Random.Range(0f, 360f);
                for (int i = 0; i < 12; i++)
                {
                    var spot = start.position + Quaternion.Euler(0f, turn + i * 30f, 0f) * Vector3.forward * reach;
                    if (!NavMesh.SamplePosition(spot, out var ground, 4f, NavMesh.AllAreas) || Vector3.Distance(ground.position, from) < reach * .7f
                        || exits.Any(exit => exit.bounds.SqrDistance(ground.position) < 12f * 12f) || !ZoneEvents.Reachable(start.position, ground.position, reach * 2.5f)) continue;
                    at = ground.position;
                    return true;
                }
            }
            return false;
        }

        // The relic is certain until this character has beaten the boss once.
        internal static void AddRelic(LootTable loot, Character defeated)
        {
            string zone = defeated.gameObject.scene.name;
            if (loot.ActualDrops == null || loot.ActualDropsQual == null || loot.ActualDrops.Count != loot.ActualDropsQual.Count
                || ZoneJournal.Found(zone) && UnityEngine.Random.value >= RelicAgain) return;
            var relic = DungeonLoot.SecretRelic(zone, HeroicRewards.ActiveTier);
            if (relic == null) return;
            loot.ActualDrops.Add(relic);
            loot.ActualDropsQual.Add(1);
        }
    }
}
