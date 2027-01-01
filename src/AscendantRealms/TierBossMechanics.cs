using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Bosses of every dungeon have moves, and learn more as the Heroic Tier rises. Each boss has its own kit of three:
    //  Normal   its signature move in a gentle form (longer warning, half the damage), repeating every 22 seconds, and
    //           from level 20 a gentle second move. Tiers 1 and 2 keep these;
    //  Tier 3+  its signature move, repeating every 16 seconds;
    //  Tier 6+  a second move every 30 seconds, often a channel that players must break;
    //  Tier 10  below 40% health, a third move joins in and the others come faster.
    // In co-op the zone owner runs the fight and tells everyone in the zone; each game resolves hazards for its own
    // player, so every player dodges for themselves.
    internal static class TierBossMechanics
    {
        internal const int BlowTier = 3, RitualTier = 6, FinalTier = 10;
        // Below these tiers the moves are gentle; the gentle second move needs a boss of this level.
        internal const int SecondMoveLevel = 20;
        private const float GentleWarning = 1.5f;
        private const float EmpowerSeconds = 25f, AddDamage = .35f, BossDamage = .20f;

        internal enum Move
        {
            // Hazards
            Slam, Scatter, Pool, Nova, Donut, Mark, Soak,
            // Channels to break
            Rally, Mend, Drain, Ward
        }

        internal readonly struct Ability
        {
            internal readonly string Name;
            internal readonly Move Move;
            internal Ability(string name, Move move) { Name = name; Move = move; }
            internal bool Channel => Move >= Move.Rally;
        }

        internal sealed class Kit
        {
            internal readonly Ability First, Second, Final;
            internal Kit(Ability first, Ability second, Ability final) { First = first; Second = second; Final = final; }
        }

        private static Ability A(string name, Move move) => new Ability(name, move);

        private static readonly Dictionary<string, Kit> Kits = new Dictionary<string, Kit>(StringComparer.Ordinal)
        {
            // Old Krakengard
            ["Overseer Orlok"] = new Kit(A("Crushing Blow", Move.Slam), A("Rallying Ritual", Move.Rally), A("Overseer's Wrath", Move.Nova)),
            ["Molorai Captain Sigrid"] = new Kit(A("Cannon Volley", Move.Scatter), A("Iron Ward", Move.Ward), A("Broadside", Move.Donut)),
            ["Molorai Brewmistress"] = new Kit(A("Spilled Brew", Move.Pool), A("Bottoms Up", Move.Mend), A("Last Round", Move.Scatter)),
            ["Molorai Archivist"] = new Kit(A("Forbidden Page", Move.Mark), A("Unwritten Word", Move.Drain), A("Final Chapter", Move.Soak)),
            ["Molorai Chef"] = new Kit(A("Cleaver Toss", Move.Slam), A("Stoke the Ovens", Move.Nova), A("Kitchen Fire", Move.Pool)),
            ["Molorai Jailor"] = new Kit(A("Chain Sweep", Move.Donut), A("Lockdown", Move.Soak), A("Riot", Move.Rally)),
            ["Molorai Spiritist"] = new Kit(A("Wailing Spirits", Move.Scatter), A("Spirit Ward", Move.Ward), A("Possession", Move.Mark)),
            // The Bonepits
            ["Zashlyn Bloodbane"] = new Kit(A("Blood Pool", Move.Pool), A("Bloodbath", Move.Mend), A("Bloodbane", Move.Nova)),
            ["An Apparition of Sivakaya"] = new Kit(A("Spectral Ring", Move.Donut), A("Soul Siphon", Move.Drain), A("Unbound", Move.Mark)),
            // Island Tomb
            ["Woe"] = new Kit(A("Grief", Move.Mark), A("Lament", Move.Soak), A("Despair", Move.Nova)),
            ["Mourning"] = new Kit(A("Tears", Move.Scatter), A("Dirge", Move.Rally), A("Black Veil", Move.Donut)),
            ["Failed Cremation"] = new Kit(A("Ashfall", Move.Pool), A("Rekindle", Move.Ward), A("Immolate", Move.Nova)),
            // World bosses: the names of the moves give them the element of the boss.
            ["Vorgath"] = new Kit(A("Earthbreaker", Move.Slam), A("Raining Debris", Move.Scatter), A("Shatter the World", Move.Nova)),
            ["Ulmireth"] = new Kit(A("Blood Rain", Move.Scatter), A("Feed", Move.Mend), A("Blood Tide", Move.Donut)),
            ["Kharzul"] = new Kit(A("Fire from the Sky", Move.Scatter), A("Burning Ground", Move.Pool), A("Eruption", Move.Nova)),
            ["Ysmera"] = new Kit(A("Drowning Pool", Move.Pool), A("Rising Tide", Move.Donut), A("Drown the World", Move.Nova)),
            ["Thornmaw"] = new Kit(A("Thorn Volley", Move.Scatter), A("Wild Growth", Move.Mend), A("Ring of Thorns", Move.Donut)),
            ["Ozrakhan"] = new Kit(A("Lightning Strikes", Move.Scatter), A("Cyclone", Move.Donut), A("Thunderclap", Move.Nova)),
            ["Grimvald"] = new Kit(A("Crushing Step", Move.Slam), A("Iron Hide", Move.Ward), A("Earthquake", Move.Donut)),
            ["Nethyra"] = new Kit(A("Shadow Mark", Move.Mark), A("Void Drain", Move.Drain), A("Outer Darkness", Move.Donut)),
            ["Bol Tharok"] = new Kit(A("Bone Shards", Move.Scatter), A("Bone Ward", Move.Ward), A("Crushing Avalanche", Move.Nova)),
            ["Seraxis"] = new Kit(A("Starfall", Move.Scatter), A("Falling Star", Move.Soak), A("Star Collapse", Move.Nova)),
            ["Morvekh"] = new Kit(A("Plague Pool", Move.Pool), A("Infection", Move.Mark), A("Plague Breath", Move.Nova)),
            ["Iskaldra"] = new Kit(A("Hail of Ice", Move.Scatter), A("Freezing Ring", Move.Donut), A("Blizzard", Move.Nova)),
            // The story: what the Lampless King took from others, and what is left of him.
            [StoryText.King] = new Kit(A("Snuff Out", Move.Slam), A("Drink the Light", Move.Drain), A("No More Mornings", Move.Donut)),
            [StoryText.Crownless] = new Kit(A("Falling Lamps", Move.Scatter), A("Carry It With Me", Move.Soak), A("Last Light", Move.Nova)),
            ["Nyx, the Longest Night"] = new Kit(A("Midnight", Move.Nova), A("Night Without End", Move.Mark), A("Dusk Closes In", Move.Donut)),
            ["Ghost of Wyland Sercher"] = new Kit(A("Chill Touch", Move.Slam), A("Possess the Living", Move.Drain), A("Wyland's Last Watch", Move.Soak)),
        };

        private const float GreatSize = 1.5f;
        // A world boss is about nine metres tall: everything it does reaches further.
        internal static float SizeOf(string boss) => WorldBoss.IsName(boss) ? GreatSize : 1f;

        private static readonly Kit Default = new Kit(A("Crushing Blow", Move.Slam), A("Rallying Ritual", Move.Rally), A("Last Stand", Move.Nova));

        internal static Kit KitOf(string boss) => boss != null && Kits.TryGetValue(boss, out var kit) ? kit : Generated(boss);

        // Each Heroic Tier is another world, and bosses fight differently in the next one: their own moves, then the same with the
        // last first, then moves they have nowhere else. A world boss keeps to its element.
        internal static Kit KitAt(string boss, int tier)
        {
            var own = KitOf(boss);
            if (tier < 1 || tier % 3 == 0) return own;
            bool world = WorldBoss.IsName(boss);
            if (tier % 3 == 1 && !own.First.Channel && !own.Final.Channel) return new Kit(own.Final, own.Second, own.First);
            if (world) return own;
            for (int salt = 0; ; salt++)
            {
                var other = Generated(boss + "|" + tier + "|" + salt);
                if (other.First.Move != own.First.Move && other.First.Move != own.Final.Move || salt >= 40) return other;
            }
        }

        // Every dungeon has boss moves; the ones with tiered loot have hand-made kits.
        internal static bool Tiered(string scene) => scene != null && (DungeonClear.IsDungeon(scene) || LootTiered(scene));

        internal static bool LootTiered(string scene) => scene != null && DungeonLoot.ContractBosses().Any(boss => boss.Scene == scene);

        // Hand-made kits for tiered-loot bosses, then any boss met in this dungeon (remembered across characters).
        internal static IEnumerable<string> Bosses(string scene) =>
            DungeonLoot.ContractBosses().Where(boss => boss.Scene == scene).Select(boss => boss.Boss)
                .Concat(BossBook.Seen(scene)).Distinct(StringComparer.Ordinal);

        private static readonly Move[] Hazards = { Move.Slam, Move.Scatter, Move.Pool, Move.Nova, Move.Donut, Move.Mark, Move.Soak };
        private static readonly Move[] Channels = { Move.Rally, Move.Mend, Move.Drain, Move.Ward };

        private static readonly Dictionary<Move, string[]> MoveNames = new Dictionary<Move, string[]>
        {
            [Move.Slam] = new[] { "Crushing Blow", "Skullsplitter", "Earthbreaker", "Hammerfall", "Brutal Smash", "Ruinous Strike" },
            [Move.Scatter] = new[] { "Hail of Stones", "Barrage", "Shrapnel", "Raining Debris", "Volley", "Falling Ash" },
            [Move.Pool] = new[] { "Corrosive Spill", "Smoldering Ground", "Venom Pool", "Black Mire", "Searing Tar", "Rot Pool" },
            [Move.Nova] = new[] { "Shockwave", "Blast Wave", "Thunderclap", "Detonation", "Eruption", "Shattering Roar" },
            [Move.Donut] = new[] { "Whirling Ruin", "Sweeping Fury", "Outer Darkness", "Ring of Thorns", "Cyclone", "Wide Arc" },
            [Move.Mark] = new[] { "Doom Mark", "Hex", "Curse of Ruin", "Death Sentence", "Brand", "Hunter's Mark" },
            [Move.Soak] = new[] { "Falling Star", "Comet", "Sundering Seal", "Burden", "Toll of the Bell", "Weight of Stone" },
            [Move.Rally] = new[] { "Call to Arms", "War Cry", "Summon the Guard", "Rallying Howl", "Muster", "Battle Hymn" },
            [Move.Mend] = new[] { "Dark Mending", "Regrowth", "Feed", "Blood Rite", "Restoring Chant", "Mend Flesh" },
            [Move.Drain] = new[] { "Mana Siphon", "Leech Spirit", "Void Drain", "Sap Will", "Wither Mind", "Soul Tax" },
            [Move.Ward] = new[] { "Stone Skin", "Bone Ward", "Barrier", "Iron Hide", "Shadow Shell", "Bulwark" },
        };

        private static int StableHash(string text)
        {
            unchecked
            {
                int hash = 17;
                foreach (char c in text ?? "") hash = hash * 31 + c;
                return hash & int.MaxValue;
            }
        }

        // Any other boss gets a stable kit of its own, chosen from its name.
        internal static Kit Generated(string boss)
        {
            int h = StableHash(boss);
            var first = Hazards[h % Hazards.Length];
            var second = (h / 7) % 2 == 0 ? Channels[(h / 14) % Channels.Length]
                : Hazards.Where(move => move != first).ElementAt((h / 14) % (Hazards.Length - 1));
            var finals = Hazards.Where(move => move != first && move != second).ToArray();
            var final = finals[(h / 101) % finals.Length];
            string Name(Move move, int salt) => MoveNames[move][(h / salt) % MoveNames[move].Length];
            return new Kit(A(Name(first, 3), first), A(Name(second, 5), second), A(Name(final, 11), final));
        }

        // What each move asks of the player, for the journal.
        internal static string Explain(Move move, bool gentle = false)
        {
            string P(int percent) => Gentle(percent, gentle) + "%";
            string S(float seconds) => F(gentle ? seconds * GentleWarning : seconds) + " seconds";
            string channel = $"A channel of {S(5f)}. Deal {(gentle ? 3 : 5)}% of the boss's health or stun it to break it; otherwise";
            return move switch
            {
                Move.Slam => $"A red circle marks the ground under the boss's target. Step out within {S(3f)} or take {P(40)} of your health.",
                Move.Scatter => $"Three small circles land around the party. Step out within {S(3f)} or take {P(30)} of your health.",
                Move.Pool => $"A pool spreads under the boss's target and burns for 10 seconds: {P(6)} of your health each second you stand in it.",
                Move.Nova => $"The boss gathers power for {S(3.5f)}, then blasts everything within 8 yards for {P(45)} of their health. Run out.",
                Move.Donut => $"A wide ring around the boss: only the space right beside it (4 yards) is safe. Everyone further out takes {P(40)}.",
                Move.Mark => $"One player is marked. After {S(5f)} the mark bursts: {P(20)} to them and {P(35)} to anyone within 5 yards. Spread out.",
                Move.Soak => $"A golden circle appears. Someone must stand in it when it lands ({P(15)} each) or the whole party takes {P(40)}.",
                Move.Rally => $"{channel} {(gentle ? "up to 2" : "up to 4")} nearby enemies heal, join in and hit 35% harder.",
                Move.Mend => $"{channel} the boss heals {P(15)}.",
                Move.Drain => $"{channel} everyone nearby loses {P(40)} of their mana.",
                _ => $"A ward of {S(8f)}. Deal {(gentle ? 5 : 8)}% of the boss's health through it or stun the boss; otherwise it heals {P(12)} and hits 20% harder."
            };
        }

        // A gentle move does half the damage (or healing, or mana drain) of the full one.
        private static int Gentle(int percent, bool gentle) => gentle ? (percent + 1) / 2 : percent;

        internal static string[] JournalFor(string boss, int tier)
        {
            var kit = KitAt(boss, tier);
            string Line(Ability ability, int from, string when) => tier >= from
                ? $"{ability.Name} ({when}, active): {Explain(ability.Move)}"
                : $"{ability.Name}: unlocks at Heroic Tier {from}.";
            string Early(Ability ability, int from, string when, string who) => tier >= from ? Line(ability, from, when)
                : $"{ability.Name} (gentle until Tier {from}{who}, active): {Explain(ability.Move, gentle: true)}";
            return new[]
            {
                Early(kit.First, BlowTier, "Tier 3+", ""),
                Early(kit.Second, RitualTier, "Tier 6+", $", bosses of level {SecondMoveLevel}+"),
                Line(kit.Final, FinalTier, "Tier 10, below 40% health")
            };
        }

        private sealed class Fight
        {
            internal float NextFirst, NextSecond, NextFinal;
            internal bool LastStand;
        }

        internal enum Shape { Circle, Donut, Mark, Soak }

        private sealed class Telegraph
        {
            internal Shape Shape;
            internal Vector3 Center;
            internal float Radius, Inner, Resolve, Delay, NextRing;
            internal int Percent, Others, Id;
            internal string Boss, Name, Marked;
        }

        private sealed class Pool
        {
            internal Vector3 Center;
            internal float Radius, Starts, Ends, NextTick, NextRing;
            internal int Percent;
            internal string Boss, Name;
        }

        private sealed class Channel
        {
            internal Character Boss;
            internal string BossName, Name;
            internal Move Move;
            internal float Ends;
            internal int StartHp, Threshold;
            internal bool Gentle;
        }

        private static readonly Dictionary<Character, Fight> Fights = new Dictionary<Character, Fight>();
        private static readonly List<Telegraph> Telegraphs = new List<Telegraph>();
        private static readonly List<Pool> Pools = new List<Pool>();
        private static readonly Dictionary<Character, float> Empowered = new Dictionary<Character, float>();
        private static Channel channel;
        private static (string Name, float Ends) shownChannel;
        private static string banner, zone;
        private static Color bannerColor;
        private static float bannerUntil, scanAt, ownerAt, nextChannelRing;
        private static int nextId;
        private static bool owner = true;
        // Set while a boss uses a gentle move.
        private static bool gentleMove;
        private static List<Character> bosses = new List<Character>();
        internal static bool Resolving { get; private set; }

        internal static event Action<string> BlowStarted;
        internal static event Action<string> BlowLanded;
        internal static event Action<string> RitualBroken;

        private static readonly Color Danger = new Color(1f, .25f, .18f), Safe = new Color(.55f, 1f, .6f),
            Gold = new Color(1f, .82f, .3f), Arcane = new Color(.62f, .36f, 1f), Venom = new Color(.45f, .9f, .35f);

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageMe)),
                prefix: new HarmonyMethod(typeof(TierBossMechanics), nameof(EmpowerPhysical)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.MagicDamageMe)),
                prefix: new HarmonyMethod(typeof(TierBossMechanics), nameof(EmpowerMagic)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.MagicDamageMe)),
                prefix: new HarmonyMethod(typeof(TierBossMechanics), nameof(HoldBlow)) { priority = Priority.Last });
        }

        private static float Boost(Character source)
        {
            if (source == null || !Empowered.TryGetValue(source, out float until) || until <= Time.time) return 0f;
            return DungeonClear.Boss(source.MyNPC, source.gameObject.scene.name) ? BossDamage : AddDamage;
        }

        private static void EmpowerPhysical(ref int __0, Character __3, ref int __6)
        {
            float boost = Boost(__3);
            if (boost <= 0f) return;
            __0 = Mathf.RoundToInt(__0 * (1f + boost));
            __6 = Mathf.RoundToInt(__6 * (1f + boost));
        }

        private static void EmpowerMagic(ref int __0, Character __3, ref int __5)
        {
            float boost = Boost(__3);
            if (boost <= 0f) return;
            __0 = Mathf.RoundToInt(__0 * (1f + boost));
            __5 = Mathf.RoundToInt(__5 * (1f + boost));
        }

        internal static bool WarningForTest => Telegraphs.Count > 0 || Pools.Count > 0 || channel != null;

        internal static void Reset()
        {
            Fights.Clear();
            Telegraphs.Clear();
            Pools.Clear();
            Empowered.Clear();
            bosses.Clear();
            channel = null;
            shownChannel = default;
            banner = null;
        }

        internal static void Tick()
        {
            var player = GameData.PlayerStats;
            var scene = SceneManager.GetActiveScene();
            if (player == null || GameData.Zoning || GameData.InCharSelect || !Tiered(scene.name) && !Champions.GreatHere && !TierTrial.Going && !VillainStory.Here)
            {
                if (Fights.Count > 0 || Telegraphs.Count > 0 || Pools.Count > 0 || channel != null) Reset();
                return;
            }
            if (zone != scene.name) { Reset(); zone = scene.name; }
            ResolveTelegraphs(player);
            TickPools(player);
            if (Empowered.Count > 0)
                foreach (var expired in Empowered.Where(entry => entry.Key == null || !entry.Key.Alive || entry.Value <= Time.time)
                    .Select(entry => entry.Key).ToArray()) Empowered.Remove(expired);
            int tier = HeroicRewards.ActiveTier;
            if (Time.unscaledTime >= ownerAt)
            {
                ownerAt = Time.unscaledTime + 1f;
                owner = !CoopInvites.Running || CoopDifficulty.CheckZoneOwner();
            }
            if (!owner) return;
            if (Time.unscaledTime >= scanAt)
            {
                scanAt = Time.unscaledTime + 2f;
                bosses = UnityEngine.Object.FindObjectsOfType<NPC>()
                    .Where(npc => npc != null && npc.gameObject.scene == scene && (TierTrial.IsLord(npc) || VillainStory.Owns(npc) || DungeonClear.Combatant(npc)
                        && (DungeonClear.Boss(npc, scene.name) || Champions.OwnName(npc.GetComponent<Character>()) != null)))
                    .Select(npc => npc.GetComponent<Character>()).Where(character => character != null).ToList();
            }
            foreach (var boss in bosses)
            {
                if (boss == null || !boss.Alive || boss.MyNPC?.CurrentAggroTarget == null)
                {
                    if (boss != null) Fights.Remove(boss);
                    continue;
                }
                if (!Fights.TryGetValue(boss, out var fight))
                    Fights[boss] = fight = new Fight { NextFirst = Time.time + 6f, NextSecond = Time.time + 14f, NextFinal = Time.time + 4f };
                if (!TierTrial.Kneeling(boss)) RunFight(boss, fight, tier);
            }
            UpdateChannel(player);
        }

        // Secret and world bosses fight under their own names.
        private static string NameOf(NPC npc) => Champions.OwnName(npc.GetComponent<Character>()) ?? DungeonClear.BossName(npc);

        private static void RunFight(Character boss, Fight fight, int tier)
        {
            var stats = boss.MyStats;
            if (stats == null) return;
            string name = NameOf(boss.MyNPC);
            var kit = KitAt(name, tier);
            // A world boss shows its last stand on every tier.
            bool world = Champions.IsWorld(boss), gentleEnd = tier < FinalTier;
            if ((tier >= FinalTier || world) && !fight.LastStand && stats.CurrentHP <= stats.CurrentMaxHP * .4f)
            {
                fight.LastStand = true;
                fight.NextFinal = Time.time + 2f;
                Announce($"{name} turns desperate: {kit.Final.Name}!", Danger);
            }
            bool busy = channel?.Boss == boss;
            if (!busy && Time.time >= fight.NextFirst)
            {
                fight.NextFirst = Time.time + (fight.LastStand && !gentleEnd ? 11f : tier < BlowTier ? 22f : 16f);
                Use(boss, name, kit.First, tier < BlowTier);
            }
            if ((tier >= RitualTier || stats.Level >= SecondMoveLevel) && !busy && Time.time >= fight.NextSecond && (!kit.Second.Channel || channel == null))
            {
                fight.NextSecond = Time.time + (fight.LastStand && !gentleEnd ? 22f : tier < RitualTier ? 38f : 30f);
                Use(boss, name, kit.Second, tier < RitualTier);
            }
            busy = channel?.Boss == boss;
            if (fight.LastStand && !busy && Time.time >= fight.NextFinal && (!kit.Final.Channel || channel == null))
            {
                fight.NextFinal = Time.time + (gentleEnd ? 24f : 14f);
                Use(boss, name, kit.Final, gentleEnd);
            }
        }

        private static void Use(Character boss, string name, Ability ability, bool gentle = false)
        {
            gentleMove = gentle;
            try { Use(boss, name, ability); }
            finally { gentleMove = false; }
        }

        private static void Use(Character boss, string name, Ability ability)
        {
            var target = boss.MyNPC.CurrentAggroTarget;
            var at = target != null ? target.transform.position : boss.transform.position;
            var players = NearbyPlayers(boss).ToList();
            float size = SizeOf(name);
            switch (ability.Move)
            {
                case Move.Slam:
                    Hazard(Shape.Circle, name, ability.Name, at, 5f * size, 0f, 3f, 40, 0, null);
                    break;
                case Move.Scatter:
                    for (int i = 0; i < 3; i++)
                    {
                        var anchor = players.Count > 0 ? players[UnityEngine.Random.Range(0, players.Count)].transform.position : at;
                        var spot = anchor + Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward * UnityEngine.Random.Range(0f, 3f) * size;
                        Hazard(Shape.Circle, name, ability.Name, spot, 3.5f * size, 0f, 3f, 30, 0, null);
                    }
                    break;
                case Move.Pool:
                    int burn = Gentle(6, gentleMove);
                    StartPool(name, ability.Name, at, 4f * size, burn);
                    Send("POOL", name, ability.Name, F(at.x), F(at.y), F(at.z), F(4f * size), burn.ToString(CultureInfo.InvariantCulture));
                    break;
                case Move.Nova:
                    Hazard(Shape.Circle, name, ability.Name, boss.transform.position, 8f * size, 0f, 3.5f, 45, 0, null);
                    break;
                case Move.Donut:
                    Hazard(Shape.Donut, name, ability.Name, boss.transform.position, 16f * size, 4f * size, 3.5f, 40, 0, null);
                    break;
                case Move.Mark:
                {
                    var marked = players.Count > 0 ? players[UnityEngine.Random.Range(0, players.Count)] : GameData.PlayerStats?.Myself;
                    string who = marked?.MyStats?.MyName;
                    if (who == null) break;
                    Hazard(Shape.Mark, name, ability.Name, marked.transform.position, 5f * size, 0f, 5f, 20, 35, who);
                    break;
                }
                case Move.Soak:
                {
                    var spot = boss.transform.position + Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward * 5f * size;
                    Hazard(Shape.Soak, name, ability.Name, spot, 3f * size, 0f, 4f, 15, 40, null);
                    break;
                }
                default:
                    StartChannel(boss, name, ability);
                    break;
            }
        }

        private static IEnumerable<Character> NearbyPlayers(Character boss)
        {
            var me = GameData.PlayerStats?.Myself;
            if (me != null && me.Alive && Vector3.Distance(me.transform.position, boss.transform.position) < 40f) yield return me;
            foreach (var character in UnityEngine.Object.FindObjectsOfType<Character>())
                if (character != null && character != me && character.Alive && character.MyNPC == null && character.Master == null
                    && character.MyStats != null && Vector3.Distance(character.transform.position, boss.transform.position) < 40f) yield return character;
        }

        private static Character FindPlayer(string name)
        {
            var me = GameData.PlayerStats;
            if (me != null && me.MyName == name) return me.Myself;
            return UnityEngine.Object.FindObjectsOfType<Character>().FirstOrDefault(character => character != null && character.MyNPC == null
                && character.Master == null && character.MyStats != null && character.MyStats.MyName == name);
        }

        internal static Character FindBoss(string name) => UnityEngine.Object.FindObjectsOfType<NPC>()
            .Where(npc => npc != null && npc.gameObject.scene.name == zone && NameOf(npc) == name)
            .Select(npc => npc.GetComponent<Character>()).FirstOrDefault(character => character != null && character.Alive);

        private static void Hazard(Shape shape, string boss, string name, Vector3 center, float radius, float inner, float delay,
            int percent, int others, string marked)
        {
            if (gentleMove)
            {
                delay *= GentleWarning;
                percent = Gentle(percent, true);
                others = Gentle(others, true);
            }
            int id = ++nextId;
            AddTelegraph(shape, boss, name, center, radius, inner, delay, percent, others, marked, id);
            Send("HAZ", boss, name, ((int)shape).ToString(CultureInfo.InvariantCulture), F(center.x), F(center.y), F(center.z), F(radius), F(inner),
                F(delay), percent.ToString(CultureInfo.InvariantCulture), others.ToString(CultureInfo.InvariantCulture), marked ?? "",
                id.ToString(CultureInfo.InvariantCulture));
        }

        private static void AddTelegraph(Shape shape, string boss, string name, Vector3 center, float radius, float inner, float delay,
            int percent, int others, string marked, int id)
        {
            Telegraphs.Add(new Telegraph
            {
                Shape = shape, Boss = boss, Name = name, Center = center, Radius = radius, Inner = inner, Delay = delay,
                Resolve = Time.time + delay, Percent = percent, Others = others, Marked = marked, Id = id
            });
            BlowStarted?.Invoke(boss);
            KeystoneVisuals.BossWarning(shape, FindBoss(boss), boss, name, center, radius, inner, delay, shape == Shape.Mark ? FindPlayer(marked) : null);
            string me = GameData.PlayerStats?.MyName;
            string advice = shape switch
            {
                Shape.Donut => "get close to the boss!",
                Shape.Mark => marked == me ? "you are marked, move away from others!" : $"{marked} is marked, stay away from them!",
                Shape.Soak => "someone stand in the golden circle!",
                _ => "get out of the red circle!"
            };
            ShowBanner($"{boss}: {name} — {advice}", delay, shape == Shape.Soak ? Gold : Danger);
        }

        private static void ResolveTelegraphs(Stats player)
        {
            var me = player.Myself;
            for (int i = Telegraphs.Count - 1; i >= 0; i--)
            {
                var hazard = Telegraphs[i];
                if (hazard.Shape == Shape.Mark)
                {
                    var marked = FindPlayer(hazard.Marked);
                    if (marked != null) hazard.Center = marked.transform.position;
                }
                if (Time.time < hazard.Resolve)
                {
                    if (Time.time >= hazard.NextRing) DrawWarning(hazard);
                    continue;
                }
                Telegraphs.RemoveAt(i);
                var color = hazard.Shape == Shape.Soak ? Gold : Danger;
                KeystoneVisuals.GroundPulse(hazard.Center, color, hazard.Radius, KeystoneParticles.Motion.Impact);
                KeystoneVisuals.BossLanded(hazard.Shape, hazard.Boss, hazard.Name, hazard.Center, hazard.Radius, hazard.Inner);
                if (me == null || !me.Alive) continue;
                float distance = Flat(me.transform.position - hazard.Center);
                switch (hazard.Shape)
                {
                    case Shape.Circle:
                        if (distance <= hazard.Radius) HitMe(player, hazard.Percent, hazard.Boss, hazard.Name);
                        break;
                    case Shape.Donut:
                        if (distance > hazard.Inner && distance <= hazard.Radius) HitMe(player, hazard.Percent, hazard.Boss, hazard.Name);
                        break;
                    case Shape.Mark:
                        if (hazard.Marked == player.MyName) HitMe(player, hazard.Percent, hazard.Boss, hazard.Name);
                        else if (distance <= hazard.Radius) HitMe(player, hazard.Others, hazard.Boss, hazard.Name);
                        break;
                    case Shape.Soak:
                        if (owner)
                        {
                            var boss = FindBoss(hazard.Boss);
                            int soakers = boss == null ? 1 : NearbyPlayers(boss).Count(character => Flat(character.transform.position - hazard.Center) <= hazard.Radius);
                            ResolveSoak(player, hazard, soakers);
                            Send("SOAK", hazard.Id.ToString(CultureInfo.InvariantCulture), soakers.ToString(CultureInfo.InvariantCulture),
                                F(hazard.Center.x), F(hazard.Center.y), F(hazard.Center.z), F(hazard.Radius),
                                hazard.Percent.ToString(CultureInfo.InvariantCulture), hazard.Others.ToString(CultureInfo.InvariantCulture), hazard.Boss, hazard.Name);
                        }
                        break;
                }
            }
        }

        private static void ResolveSoak(Stats player, Telegraph hazard, int soakers)
        {
            var me = player.Myself;
            if (me == null || !me.Alive) return;
            bool inside = Flat(me.transform.position - hazard.Center) <= hazard.Radius;
            if (soakers == 0)
            {
                HitMe(player, hazard.Others, hazard.Boss, hazard.Name);
                ShowBanner($"Nobody caught {hazard.Name}!", 2f, Danger);
            }
            else if (inside) HitMe(player, hazard.Percent, hazard.Boss, hazard.Name);
        }

        private static void DrawWarning(Telegraph hazard)
        {
            hazard.NextRing = Time.time + .45f;
            float progress = Mathf.Clamp01(1f - (hazard.Resolve - Time.time) / Mathf.Max(.1f, hazard.Delay));
            var center = hazard.Center + Vector3.up * .1f;
            switch (hazard.Shape)
            {
                case Shape.Donut:
                    KeystoneVisuals.Ring(center, hazard.Radius, Danger);
                    KeystoneVisuals.Ring(center, hazard.Inner, Safe);
                    KeystoneVisuals.Ring(center, Mathf.Lerp(hazard.Radius, hazard.Inner, progress), Color.Lerp(Danger, Color.white, .35f));
                    break;
                case Shape.Soak:
                    KeystoneVisuals.Ring(center, hazard.Radius, Gold);
                    KeystoneVisuals.Ring(center, Mathf.Max(.4f, hazard.Radius * progress), Color.Lerp(Gold, Color.white, .4f));
                    break;
                case Shape.Mark:
                    KeystoneVisuals.Ring(center, hazard.Radius, Arcane);
                    KeystoneVisuals.Ring(center, Mathf.Max(.4f, hazard.Radius * progress), Color.Lerp(Arcane, Color.white, .35f));
                    break;
                default:
                    KeystoneVisuals.Ring(center, hazard.Radius, Danger);
                    KeystoneVisuals.Ring(center, Mathf.Max(.4f, hazard.Radius * progress), Color.Lerp(Danger, Color.white, .35f));
                    break;
            }
        }

        private static void StartPool(string boss, string name, Vector3 center, float radius, int percent)
        {
            Pools.Add(new Pool { Boss = boss, Name = name, Center = center, Radius = radius, Percent = percent,
                Starts = Time.time + 1.5f, Ends = Time.time + 11.5f });
            BlowStarted?.Invoke(boss);
            KeystoneVisuals.BossPool(boss, name, center, radius, 11.5f);
            ShowBanner($"{boss}: {name} — don't stand in the pool!", 2.5f, Venom);
        }

        private static void TickPools(Stats player)
        {
            for (int i = Pools.Count - 1; i >= 0; i--)
            {
                var pool = Pools[i];
                if (Time.time >= pool.Ends) { Pools.RemoveAt(i); continue; }
                if (Time.time >= pool.NextRing)
                {
                    pool.NextRing = Time.time + .5f;
                    KeystoneVisuals.Ring(pool.Center + Vector3.up * .1f, pool.Radius, Venom);
                    if (Time.time >= pool.Starts) KeystoneParticles.Emit(pool.Center, Venom, KeystoneParticles.Motion.Spores, 6, pool.Radius * .8f, .6f);
                }
                if (Time.time < pool.Starts || Time.time < pool.NextTick) continue;
                pool.NextTick = Time.time + 1f;
                var me = player.Myself;
                if (me != null && me.Alive && Flat(me.transform.position - pool.Center) <= pool.Radius)
                    HitMe(player, pool.Percent, pool.Boss, pool.Name, quiet: true);
            }
        }

        private static float Flat(Vector3 offset)
        {
            offset.y = 0f;
            return offset.magnitude;
        }

        // A share of the player's health. What makes enemies hit harder on Heroic Tiers must not raise it: it once turned 15% into
        // twice the player's health. What protects the player still counts.
        private static int blow;
        private static void HoldBlow(Character __instance, ref int __0, ref int __5)
        {
            if (!Resolving || blow <= 0 || __instance != GameData.PlayerStats?.Myself) return;
            __0 = Math.Min(__0, blow);
            __5 = Math.Min(__5, blow);
        }

        internal static int Blow(Stats player, int percent, Character source)
        {
            int damage = blow = Mathf.Max(1, player.CurrentMaxHP * percent / 100);
            Resolving = true;
            try { player.Myself.MagicDamageMe(damage, false, GameData.DamageType.Magic, source, 0f, damage); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Boss mechanic: " + exception.Message); }
            finally { Resolving = false; blow = 0; }
            return damage;
        }

        private static void HitMe(Stats player, int percent, string boss, string name, bool quiet = false)
        {
            var me = player.Myself;
            if (me == null || !me.Alive || percent <= 0) return;
            int damage = Blow(player, percent, FindBoss(boss) ?? me);
            if (!quiet) UpdateSocialLog.LogAdd($"{boss}'s {name} hits you for {damage}.", "red");
            BlowLanded?.Invoke(boss);
        }

        private static int HealFor(Character boss, int percent) => (int)(boss.MyStats.CurrentMaxHP * (long)percent / (Champions.IsWorld(boss) ? 500 : 100));

        private static void StartChannel(Character boss, string name, Ability ability)
        {
            var stats = boss.MyStats;
            bool ward = ability.Move == Move.Ward;
            float seconds = (ward ? 8f : 5f) * (gentleMove ? GentleWarning : 1f);
            channel = new Channel
            {
                Boss = boss, BossName = name, Name = ability.Name, Move = ability.Move, Ends = Time.time + seconds, StartHp = stats.CurrentHP,
                // A world boss has so much health that a small part of it has to do.
                Threshold = Mathf.Max(1, Mathf.RoundToInt(stats.CurrentMaxHP * (gentleMove ? ward ? .05f : .03f : ward ? .08f : .05f) * (Champions.IsWorld(boss) ? .25f : 1f))),
                Gentle = gentleMove
            };
            ShowChannel(name, ability.Name, ability.Move, seconds);
            Send("CH", name, ability.Name, ((int)ability.Move).ToString(CultureInfo.InvariantCulture), F(seconds));
        }

        private static void UpdateChannel(Stats player)
        {
            if (channel == null) return;
            var boss = channel.Boss;
            if (boss == null || !boss.Alive) { EndChannel(player, broken: true); return; }
            int taken = channel.StartHp - boss.MyStats.CurrentHP;
            if (taken >= channel.Threshold || boss.MyStats.Stunned || boss.MyStats.Feared) { EndChannel(player, broken: true); return; }
            if (Time.time >= nextChannelRing)
            {
                nextChannelRing = Time.time + .5f;
                KeystoneVisuals.Ring(boss.transform.position + Vector3.up * .1f, 2.5f, Arcane);
            }
            if (Time.time < channel.Ends) return;
            Complete(boss, channel.Move, channel.Gentle);
            EndChannel(player, broken: false);
        }

        private static void Complete(Character boss, Move move, bool gentle)
        {
            var stats = boss.MyStats;
            switch (move)
            {
                case Move.Rally:
                {
                    var target = boss.MyNPC.CurrentAggroTarget;
                    int rallied = 0;
                    foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
                    {
                        if (rallied >= (gentle ? 2 : 4)) break;
                        var ally = npc != null ? npc.GetComponent<Character>() : null;
                        if (ally == null || ally == boss || !ally.Alive || !DungeonClear.Combatant(npc) || DungeonClear.Boss(npc, zone)
                            || Vector3.Distance(ally.transform.position, boss.transform.position) > 35f) continue;
                        ally.MyStats.HealMe(ally.MyStats.CurrentMaxHP);
                        Empowered[ally] = Time.time + EmpowerSeconds;
                        if (target != null) npc.ForceAggroOn(target);
                        KeystoneVisuals.BossAlly(ally);
                        rallied++;
                    }
                    Empowered[boss] = Time.time + EmpowerSeconds;
                    if (rallied == 0) stats.HealMe(HealFor(boss, 8));
                    break;
                }
                case Move.Mend:
                    stats.HealMe(HealFor(boss, Gentle(15, gentle)));
                    break;
                case Move.Ward:
                    stats.HealMe(HealFor(boss, Gentle(12, gentle)));
                    Empowered[boss] = Time.time + EmpowerSeconds;
                    break;
            }
            KeystoneVisuals.GroundPulse(boss.transform.position, Arcane, 4f, KeystoneParticles.Motion.Wisps);
        }

        private static void EndChannel(Stats player, bool broken)
        {
            var ended = channel;
            channel = null;
            Send("CHEND", ended.BossName, ended.Name, ((int)ended.Move).ToString(CultureInfo.InvariantCulture), broken ? "1" : "0", ended.Gentle ? "1" : "0");
            ChannelEnded(player, ended.BossName, ended.Name, ended.Move, broken, ended.Gentle);
        }

        private static void ChannelEnded(Stats player, string boss, string name, Move move, bool broken, bool gentle)
        {
            shownChannel = default;
            KeystoneVisuals.BossChannelEnd(FindBoss(boss), boss, name, move, broken, player?.Myself);
            if (broken)
            {
                ShowBanner($"{name} is broken!", 2f, Safe);
                RitualBroken?.Invoke(boss);
                return;
            }
            string result = move switch
            {
                Move.Rally => "its allies rally and strike harder!",
                Move.Mend => "it heals!",
                Move.Drain => "your mana is drained!",
                _ => "it heals and grows stronger!"
            };
            ShowBanner($"{boss} completes {name}: {result}", 3f, Danger);
            var me = player?.Myself;
            if (move == Move.Drain && me != null && me.Alive)
            {
                var bossCharacter = FindBoss(boss);
                if (bossCharacter == null || Vector3.Distance(bossCharacter.transform.position, me.transform.position) < 30f)
                {
                    int lost = player.CurrentMana * Gentle(40, gentle) / 100;
                    player.CurrentMana -= lost;
                    if (lost > 0) UpdateSocialLog.LogAdd($"{boss}'s {name} drains {lost} of your mana.", "red");
                }
            }
        }

        private static void ShowChannel(string boss, string name, Move move, float seconds)
        {
            shownChannel = (name, Time.time + seconds);
            KeystoneVisuals.BossChannelStart(FindBoss(boss), boss, name, move, seconds);
            string how = move == Move.Ward ? "hit through the ward or stun it" : "hit it hard or stun it";
            ShowBanner($"{boss} begins {name} — {how} to break it!", seconds, Arcane);
        }

        // Only here, not for the others in co-op.
        internal static void Tell(string message, Color color)
        {
            find = message;
            findColor = color;
            findUntil = Time.unscaledTime + 4f;
        }
        // A find has its own line, so it never takes the place of a boss's warning.
        private static string find;
        private static Color findColor;
        private static float findUntil;

        internal static void Announce(string message, Color color)
        {
            ShowBanner(message, 3f, color);
            Send("SAY", message);
        }

        private static void ShowBanner(string message, float seconds, Color color)
        {
            banner = message;
            bannerColor = color;
            bannerUntil = Time.unscaledTime + seconds;
        }

        private static string F(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        // BOSS|kind|scene|...
        private static void Send(string kind, params string[] parts)
        {
            if (!CoopInvites.Running || zone == null) return;
            var message = new object[parts.Length + 3];
            message[0] = "BOSS";
            message[1] = kind;
            message[2] = zone;
            Array.Copy(parts, 0, message, 3, parts.Length);
            foreach (string name in DungeonClear.PlayersHere(zone)) CoopTrade.SendZone(name, message);
        }

        internal static void Receive(string from, string[] parts)
        {
            if (parts.Length < 4 || parts[2] != SceneManager.GetActiveScene().name || CoopDifficulty.CheckZoneOwner()) return;
            zone = parts[2];
            float N(int index) => index < parts.Length && float.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ? value : 0f;
            int I(int index) => Mathf.RoundToInt(N(index));
            string S(int index) => index < parts.Length ? parts[index] : "";
            var player = GameData.PlayerStats;
            switch (parts[1])
            {
                case "HAZ" when parts.Length >= 16:
                    AddTelegraph((Shape)I(5), S(3), S(4), new Vector3(N(6), N(7), N(8)), N(9), N(10), N(11), I(12), I(13),
                        S(14).Length == 0 ? null : S(14), I(15));
                    break;
                case "SOAK" when parts.Length >= 13 && player != null:
                    Telegraphs.RemoveAll(hazard => hazard.Shape == Shape.Soak && hazard.Id == I(3));
                    ResolveSoak(player, new Telegraph
                    {
                        Shape = Shape.Soak, Center = new Vector3(N(5), N(6), N(7)), Radius = N(8), Percent = I(9), Others = I(10),
                        Boss = S(11), Name = S(12)
                    }, I(4));
                    break;
                case "POOL" when parts.Length >= 10:
                    StartPool(S(3), S(4), new Vector3(N(5), N(6), N(7)), N(8), I(9));
                    break;
                case "CH" when parts.Length >= 7:
                    ShowChannel(S(3), S(4), (Move)I(5), N(6));
                    break;
                case "CHEND" when parts.Length >= 7:
                    ChannelEnded(player, S(3), S(4), (Move)I(5), S(6) == "1", S(7) == "1");
                    break;
                case "SAY":
                    ShowBanner(S(3), 3f, Danger);
                    break;
            }
        }

        // For the live test: the telegraphs and pools on the ground, as move name, damage percent and seconds of warning.
        internal static IEnumerable<(string Name, int Percent, float Delay)> Warnings() =>
            Telegraphs.Select(hazard => (hazard.Name, hazard.Percent, hazard.Delay)).Concat(Pools.Select(pool => (pool.Name, pool.Percent, 1.5f)));

        internal static void Draw(GUIStyle style)
        {
            // Below the panels at the top, however many there are.
            float top = Mathf.Max(Screen.height * .18f, Mathf.Max(RaidVows.PanelBottom, DungeonRuns.PanelBottom) + 8f);
            if (find != null && Time.unscaledTime < findUntil) Line(find, findColor, top + 38f, style);
            if (banner == null || Time.unscaledTime > bannerUntil) return;
            string text = banner;
            if (shownChannel.Name != null && shownChannel.Ends > Time.time) text += $"  ({shownChannel.Ends - Time.time:0.0}s)";
            Line(text, bannerColor, top, style);
        }

        private static void Line(string text, Color color, float top, GUIStyle style)
        {
            float width = Mathf.Min(760f, Screen.width - 40f);
            var area = new Rect((Screen.width - width) / 2f, top, width, 34f);
            var old = GUI.contentColor;
            GUI.contentColor = Color.black;
            GUI.Label(new Rect(area.x + 2, area.y + 2, area.width, area.height), text, style);
            GUI.contentColor = Color.Lerp(color, Color.white, .3f);
            GUI.Label(area, text, style);
            GUI.contentColor = old;
        }
    }
}
