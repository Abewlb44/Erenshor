using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Champions: about one ordinary enemy in twenty, in every dungeon, raid and outdoor zone, is a champion. It is a little larger,
    // tinted, has 80% more health and hits 20% harder, and has a trait of its own (sometimes two from level 20). It gives two
    // and a half times the experience, three times the gold and a much better chance of gear.
    // From level 8, half of them also carry one of the curses of the dungeon contracts (EnemyCurses).
    // In co-op the zone owner chooses them and runs their traits; the others are told which enemies they are.
    internal static class Champions
    {
        [Flags]
        internal enum Trait { None = 0, Vampiric = 1, Frenzied = 2, Warded = 4, Splitting = 8, Warlord = 16, Secret = 32, World = 64, Captain = 128, Nemesis = 256 }
        // Those with far more health than a champion: a warlord, the captain of a stronghold and a nemesis.
        private const Trait Leaders = Trait.Warlord | Trait.Captain | Trait.Nemesis;

        internal const float Chance = .05f, Health = 1.8f, Damage = 1.2f, FrenzyDamage = 1.25f, FrenzyDelay = .6f, FrenzyBelow = .4f,
            ExperienceFactor = 2.5f, WardShare = .25f, WardAbsorb = .8f, VampireHeal = .02f, SplitHealth = .35f, GearChance = .6f, OutdoorGearChance = .3f;
        internal const int LowestLevel = MinimumLevel;
        private const int MinimumLevel = 3, TwoTraitLevel = 20, GoldFactor = 3, CurseLevel = 8;
        private const float TwoTraitChance = .35f, Size = 1.2f, CurseChance = .5f;
        // The roaming warlord of a zone event is a champion with two traits, far more health and twice a champion's experience.
        internal const float WarlordHealth = 3.5f, WarlordExperience = 5f;
        private const float WarlordSize = 1.35f, SecretSize = 1.5f;
        internal const float WorldHeight = 9f;

        internal static float Height(Character character)
        {
            float height = 0f;
            foreach (var body in character.GetComponentsInChildren<Renderer>())
                if (body.enabled && (body is SkinnedMeshRenderer || body is MeshRenderer)) height = Mathf.Max(height, body.bounds.size.y);
            return height;
        }

        // A world boss towers over everyone, even if it was a faerie before.
        private static float WorldScale(Character character)
        {
            float height = Height(character);
            return height > .1f ? Mathf.Clamp(WorldHeight / height, 1.5f, 9f) : 2.6f;
        }
        internal static readonly Color SecretColor = new Color(.78f, .32f, 1f);

        private sealed class State
        {
            internal Trait Traits;
            internal DungeonTrials.Curse Curse;
            internal float Ward, NextRing;
            internal int Bonus;
            internal float Power = 1f;
            internal bool Announced, WardBroken;
            internal GameObject Prefab;
        }

        private static readonly Dictionary<Character, State> Living = new Dictionary<Character, State>();
        private static readonly HashSet<int> Seen = new HashSet<int>();
        private static readonly HashSet<NPC> Splits = new HashSet<NPC>();
        private static readonly List<(GameObject Prefab, Vector3 At, Quaternion Facing, Character Killer, int Level, int Health)> SplitQueue =
            new List<(GameObject, Vector3, Quaternion, Character, int, int)>();
        private static readonly List<(NPC Npc, Character Killer, int Level, int Health, float Until)> NewSplits = new List<(NPC, Character, int, int, float)>();
        private static readonly AccessTools.FieldRef<Character, int> Experience = AccessTools.FieldRefAccess<Character, int>("xp");
        private static readonly AccessTools.FieldRef<Stats, float> AttackDelay = AccessTools.FieldRefAccess<Stats, float>("ActualMHAtkDelay");
        private static readonly int Tint = Shader.PropertyToID("_Color");
        // People are drawn with a colour for each part of their clothes instead of one for the whole model.
        private static readonly int[] ClothesTints = new[] { "_Color_Primary", "_Color_Secondary", "_Color_Leather_Primary", "_Color_Leather_Secondary",
            "_Color_Metal_Primary", "_Color_Metal_Secondary", "_Color_Metal_Dark" }.Select(Shader.PropertyToID).ToArray();
        private static int scene;
        private static float scanAt, showAt, sendAt;
        private static bool owner = true;
        private static Type entityType;
        private static System.Reflection.FieldInfo entityId;
        // The live test makes champions itself.
        internal static bool Paused;

        internal static void Install(Harmony harmony)
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(Champions), name);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageMe)),
                prefix: Hook(nameof(BeforePhysical)), postfix: Hook(nameof(AfterHit)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.MagicDamageMe)),
                prefix: Hook(nameof(BeforeMagic)), postfix: Hook(nameof(AfterHit)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "ResetMHAtkDelay", new[] { typeof(bool), typeof(float) }),
                postfix: Hook(nameof(QuickenFrenzied)));
        }

        // Whether this game runs the zone's enemies.
        internal static bool Owner => owner;
        internal const float DamageFactor = Damage;
        // The enemies of a tier's trial are worth as little.
        internal static bool IsSplit(NPC npc) => npc != null && (Splits.Count > 0 && Splits.Contains(npc) || TierTrial.Owns(npc) || VillainStory.Owns(npc));
        internal static bool IsChampion(Character character) => character != null && Living.ContainsKey(character);
        internal static bool IsSecret(Character character) => character != null && Living.TryGetValue(character, out var state) && (state.Traits & Trait.Secret) != 0;
        internal static bool IsWorld(Character character) => character != null && Living.TryGetValue(character, out var state) && (state.Traits & Trait.World) != 0;
        internal static bool GreatHere => Living.Count > 0 && Living.Any(pair => pair.Key != null && pair.Key.Alive && (pair.Value.Traits & (Trait.Secret | Trait.World)) != 0);
        // Secret and world bosses have names of their own.
        internal static IEnumerable<Character> Elites => Living.Where(pair => pair.Key != null && pair.Key.Alive && (pair.Value.Traits & (Trait.Secret | Trait.World)) == 0).Select(pair => pair.Key);
        internal static string OwnName(Character character) => IsSecret(character) ? SecretBosses.In(character.gameObject.scene.name)?.Name : IsWorld(character) ? WorldBoss.NameIn(character.gameObject.scene.name) : null;
        internal static bool IsChampion(LootTable loot) => loot != null && Living.Count > 0 && IsChampion(loot.GetComponent<Character>());
        internal static Trait TraitsOf(Character character) => character != null && Living.TryGetValue(character, out var state) ? state.Traits : Trait.None;
        internal static DungeonTrials.Curse CurseOf(Character character) => cursed > 0 && Living.TryGetValue(character, out var state) ? state.Curse : DungeonTrials.Curse.None;
        internal static void CurseForTest(Character character, DungeonTrials.Curse curse) { if (Living.TryGetValue(character, out var state)) { state.Curse = curse; state.Announced = false; cursed++; } }
        // How many here were given a curse.
        private static int cursed;
        internal static bool AnyCursed => cursed > 0;
        internal static float WardOf(Character character) => character != null && Living.TryGetValue(character, out var state) ? state.Ward : 0f;
        internal static float DropChance(LootTable loot, float usual) => IsChampion(loot) ? Math.Max(usual, GearChance) : usual;

        internal static string Title(Trait traits) => string.Join(" ", new[] { Trait.Splitting, Trait.Warded, Trait.Frenzied, Trait.Vampiric }
            .Where(trait => (traits & trait) != 0).Select(trait => trait.ToString()));

        private static string Explain(Trait traits) => string.Join(" ", new (Trait Trait, string Text)[]
        {
            (Trait.Vampiric, "Its hits heal it."),
            (Trait.Frenzied, "It attacks faster and harder below 40% health."),
            (Trait.Warded, "Its ward absorbs most damage until you break it."),
            (Trait.Splitting, "It splits in two when it dies.")
        }.Where(entry => (traits & entry.Trait) != 0).Select(entry => entry.Text));

        // What it is called: "Warded Champion", or "Warded Warlord".
        internal static string Rank(Trait traits) => (Title(traits) + ((traits & Trait.World) != 0 ? " World Boss" : (traits & Trait.Secret) != 0 ? " Secret Boss" : (traits & Trait.Nemesis) != 0 ? " Nemesis" : (traits & Trait.Captain) != 0 ? " Captain" : (traits & Trait.Warlord) != 0 ? " Warlord" : " Champion")).Trim();

        internal static Color TintOf(Character character) => ColorOf(TraitsOf(character));
        private static Color ColorOf(Trait traits) => (traits & Trait.World) != 0 ? WorldBoss.Tint : (traits & Trait.Secret) != 0 ? SecretColor : (traits & Trait.Nemesis) != 0 ? new Color(.95f, .12f, .2f) : (traits & Trait.Captain) != 0 ? new Color(1f, .5f, .2f) : (traits & Trait.Warlord) != 0 ? new Color(1f, .78f, .25f) : (traits & Trait.Vampiric) != 0 ? new Color(1f, .25f, .3f)
            : (traits & Trait.Frenzied) != 0 ? new Color(1f, .58f, .16f) : (traits & Trait.Warded) != 0 ? new Color(.36f, .66f, 1f) : new Color(.5f, .95f, .4f);

        private static bool Zone(string name) => DungeonClear.IsDungeon(name) || DungeonClear.IsOutdoor(name) || DungeonClear.IsRaid(name);

        // An ordinary enemy at full health and out of combat: no bosses, named or rare enemies, quest targets or scripted ones.
        private static bool Eligible(NPC npc, Character character, string zone) => Refusal(npc, character, zone) == null;

        // Why an enemy cannot be a champion, or null when it can.
        internal static string Refusal(NPC npc, Character character, string zone, bool wounded = false)
        {
            if (!DungeonClear.Combatant(npc)) return "not an enemy";
            bool raid = DungeonClear.IsRaid(zone);
            // Everything in a raid is meant for a group and gives boss experience, so there only the raid's own bosses count.
            if (DungeonClear.Boss(npc, zone) || character.BossXp > 1f && !raid) return "boss";
            if (npc.GroupEncounter && !raid) return "group encounter";
            if (raid && RaidVows.Scripted(npc)) return "part of a boss fight";
            if (character.Invulnerable || npc.GetComponent<NPCInvuln>() != null) return "protected";
            if (character.Master != null) return "summoned";
            if (character.QuestCompleteOnDeath != null || character.SpawnOnDeath != null || !string.IsNullOrEmpty(npc.SetAchievementOnDefeat)) return "quest target";
            var stats = character.MyStats;
            if (stats.Level < MinimumLevel) return "low level";
            if (!wounded && stats.CurrentHP < stats.CurrentMaxHP || npc.CurrentAggroTarget != null) return "in combat";
            var prefab = PrefabOf(npc, out bool rare);
            if (prefab == null) return "no spawn point";
            if (rare) return "rare";
            // A name with a single placement in the zone is a named enemy.
            return DungeonClear.Placements(npc, zone) > 1 ? null : "single placement";
        }

        // What the enemy was made from. A spawn point does not always remember, so look for the name among its choices.
        internal static GameObject PrefabOf(NPC npc, out bool rare)
        {
            rare = false;
            var spawn = npc.GetSpawnPoint();
            if (spawn == null) return null;
            GameObject Find(List<GameObject> choices) => choices?.FirstOrDefault(choice => choice != null
                && choice.GetComponent<NPC>() is NPC made && made.NPCName == npc.NPCName);
            var common = Find(spawn.CommonSpawns);
            if (common != null) return common;
            var uncommon = Find(spawn.RareSpawns);
            rare = uncommon != null;
            return uncommon;
        }

        internal static void Tick()
        {
            var active = SceneManager.GetActiveScene();
            if (GameData.PlayerStats == null || GameData.Zoning || GameData.InCharSelect || !Zone(active.name))
            {
                if (scene != 0) Reset();
                return;
            }
            if (scene != active.handle) { Reset(); scene = active.handle; scanAt = Time.unscaledTime + 2f; }
            if (SplitQueue.Count > 0) SpawnSplits();
            if (NewSplits.Count > 0) PrepareSplits();
            if (Time.unscaledTime >= scanAt)
            {
                scanAt = Time.unscaledTime + 2f;
                owner = !CoopInvites.Running || CoopDifficulty.CheckZoneOwner();
                Scan(active);
            }
            if (owner && CoopInvites.Running && Living.Count > 0 && Time.unscaledTime >= sendAt)
            {
                sendAt = Time.unscaledTime + 4f;
                Broadcast(active.name);
            }
            if (Living.Count > 0 && Time.unscaledTime >= showAt)
            {
                showAt = Time.unscaledTime + .5f;
                Show();
            }
        }

        internal static void Reset()
        {
            Living.Clear();
            Seen.Clear();
            Splits.Clear();
            SplitQueue.Clear();
            NewSplits.Clear();
            cursed = 0;
            scene = 0;
        }

        private static void Scan(Scene active)
        {
            foreach (var gone in Living.Keys.Where(character => character == null).ToArray()) Living.Remove(gone);
            Splits.RemoveWhere(npc => npc == null);
            if (Paused) return;
            foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
            {
                if (npc == null || npc.gameObject.scene != active || Seen.Contains(npc.GetInstanceID())) continue;
                var character = npc.GetComponent<Character>();
                // Wait until the game has set the enemy up.
                if (character?.MyStats == null || character.MyNPC == null || character.MyStats.CurrentMaxHP <= 0 || !character.Alive || npc.NamePlate == null) continue;
                Seen.Add(npc.GetInstanceID());
                if (!owner || UnityEngine.Random.value >= DungeonTwists.ChampionChance(Chance) * TierLayout.ChampionFactor || TierSquads.RoleOf(character) != TierSquads.Role.None || TierGates.Keeps(character)
                    || !Eligible(npc, character, active.name)) continue;
                Promote(character, Roll(character), curse: RollCurse(character));
            }
        }

        // Raids always have enough champions for their vow: some of the enemies that are far away become them.
        internal static void Fill(string zone, int wanted)
        {
            if (Paused || !owner || GameData.PlayerStats?.Myself == null) return;
            wanted -= Living.Count(pair => pair.Key != null && pair.Key.Alive && (pair.Value.Traits & (Trait.Secret | Trait.World)) == 0);
            if (wanted <= 0) return;
            foreach (var npc in ZoneEvents.Recruits(zone, GameData.PlayerStats).OrderBy(_ => UnityEngine.Random.value).Take(wanted))
            {
                var character = npc.GetComponent<Character>();
                Promote(character, Roll(character), curse: RollCurse(character));
            }
        }

        private static Trait Roll(Character character)
        {
            var choices = new List<Trait> { Trait.Vampiric, Trait.Frenzied, Trait.Warded };
            if (CanSplit(character)) choices.Add(Trait.Splitting);
            var first = choices[UnityEngine.Random.Range(0, choices.Count)];
            if (character.MyStats.Level < TwoTraitLevel || UnityEngine.Random.value >= TwoTraitChance) return first;
            choices.Remove(first);
            return first | choices[UnityEngine.Random.Range(0, choices.Count)];
        }

        private static DungeonTrials.Curse RollCurse(Character character) => character.MyStats.Level < CurseLevel || UnityEngine.Random.value >= CurseChance
            ? DungeonTrials.Curse.None : EnemyCurses.ForElites[UnityEngine.Random.Range(0, EnemyCurses.ForElites.Length)];

        // New enemies cannot be shared with a co-op party, so champions only split when you play alone.
        private static bool CanSplit(Character character) => !CoopInvites.Running
            && PrefabOf(character.MyNPC, out _) != null;

        // A champion that becomes the zone's secret boss: the new rank replaces the old one, with its health and experience.
        internal static void Demote(Character character)
        {
            if (character == null || !Living.TryGetValue(character, out var state)) return;
            Living.Remove(character);
            Experience(character) -= state.Bonus;
            bool warlord = (state.Traits & Leaders) != 0;
            ScaleHealth(character.MyStats, 1f / (warlord ? WarlordHealth : Health));
            character.transform.localScale /= warlord ? WarlordSize : Size;
        }

        internal static void Promote(Character character, Trait traits, float health = 0f, DungeonTrials.Curse curse = DungeonTrials.Curse.None, float power = 1f)
        {
            if (character == null || traits == Trait.None || Living.ContainsKey(character)) return;
            var stats = character.MyStats;
            // A great boss is made of an ordinary enemy, but not of what the open world adds to those.
            float usual = (traits & (Trait.Secret | Trait.World)) != 0 && OpenWorldHealth.Applies(character.GetComponent<NPC>()) ? OpenWorldHealth.More : 1f;
            ScaleHealth(stats, (health > 0f ? health : (traits & Leaders) != 0 ? WarlordHealth : Health) / usual);
            var state = Mark(character, traits, curse);
            state.Power = power;
            if ((traits & Trait.Warded) != 0) state.Ward = stats.CurrentMaxHP * WardShare;
            if ((traits & Trait.Splitting) != 0) state.Prefab = PrefabOf(character.MyNPC, out _);
        }

        // What every player in the zone needs: the experience (each game awards its own player) and the looks.
        private static State Mark(Character character, Trait traits, DungeonTrials.Curse curse)
        {
            var state = Living[character] = new State { Traits = traits, Curse = curse };
            if (curse != DungeonTrials.Curse.None) cursed++;
            Seen.Add(character.MyNPC != null ? character.MyNPC.GetInstanceID() : 0);
            bool warlord = (traits & Leaders) != 0, secret = (traits & Trait.Secret) != 0, world = (traits & Trait.World) != 0;
            // A world boss gives its experience to everyone at the end instead.
            Experience(character) += state.Bonus = Mathf.RoundToInt(((world ? 1f : secret ? SecretBosses.Experience : warlord ? WarlordExperience : ExperienceFactor) - 1f) * NormalExperience(character));
            character.transform.localScale *= world ? WorldScale(character) : secret ? SecretSize : warlord ? WarlordSize : Size;
            var color = Color.Lerp(Color.white, ColorOf(traits), .55f);
            var block = new MaterialPropertyBlock();
            foreach (var renderer in character.GetComponentsInChildren<Renderer>())
            {
                if (!(renderer is SkinnedMeshRenderer || renderer is MeshRenderer) || renderer.GetComponent<TMPro.TMP_Text>() != null) continue;
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    var material = materials[i];
                    if (material == null) continue;
                    renderer.GetPropertyBlock(block, i);
                    if (material.HasProperty(Tint)) block.SetColor(Tint, material.GetColor(Tint) * color);
                    foreach (int part in ClothesTints)
                        if (material.HasProperty(part)) block.SetColor(part, Color.Lerp(material.GetColor(part), ColorOf(traits), .5f));
                    renderer.SetPropertyBlock(block, i);
                }
            }
            return state;
        }

        // What the game awards for an ordinary enemy: its own experience and, from the player's level up, a bonus that grows
        // with the difference in level.
        internal static int NormalExperience(Character enemy)
        {
            int level = enemy.MyStats.Level, player = GameData.PlayerStats != null ? GameData.PlayerStats.Level : level;
            int steps = level < player ? 0 : Math.Min(5, level - player + (player > 10 ? 1 : 0));
            return Math.Max(1, Math.Max(0, Experience(enemy)) + steps * level);
        }

        // Changes the enemy's own base health, so every later recalculation keeps it.
        private const double MostHealth = 2000000000.0;
        internal static void ScaleHealth(Stats stats, float factor)
        {
            int before = stats.CurrentMaxHP, goal = (int)Math.Min(MostHealth, Math.Max(1.0, Math.Round(before * (double)factor)));
            if (before <= 0 || goal == before) return;
            // Tier and co-op scaling multiply what is added: start from the base, so that even a raid boss stays within a number's limits.
            int added = (int)Math.Round(stats.BaseHP * ((double)goal / before - 1.0));
            if (added == 0) added = goal > before ? 1 : -1;
            int from = before;
            for (int i = 0; i < 3 && added != 0; i++)
            {
                stats.BaseHP += added;
                stats.CalcStats();
                int now = stats.CurrentMaxHP;
                if (now == from || Math.Abs((long)now - goal) <= goal / 50) break;
                (added, from) = ((int)Math.Round((goal - (double)now) * added / ((double)now - from)), now);
            }
            stats.CurrentHP = stats.CurrentMaxHP;
        }

        private static void Show()
        {
            var me = GameData.PlayerStats.Myself;
            if (me == null) return;
            foreach (var pair in Living)
            {
                var character = pair.Key;
                var state = pair.Value;
                if (character == null || !character.Alive) continue;
                var npc = character.MyNPC;
                float distance = Vector3.Distance(character.transform.position, me.transform.position);
                if (distance > 60f) continue;
                var plate = npc != null ? npc.NamePlateTxt : null;
                string own = (state.Traits & Trait.Secret) != 0 ? SecretBosses.In(character.gameObject.scene.name)?.Full
                    : (state.Traits & Trait.World) != 0 ? WorldBoss.FullNameIn(character.gameObject.scene.name) : (state.Traits & Trait.Nemesis) != 0 ? Nemesis.Full : Patrols.NameOf(character);
                // The game rewrites the name now and then.
                if (plate != null && plate.text.IndexOf('\n') < 0)
                    plate.text = $"{own ?? plate.text}\n<size=75%><color=#{ColorUtility.ToHtmlStringRGB(Color.Lerp(ColorOf(state.Traits), Color.white, .25f))}>{Rank(state.Traits)}</color>{(state.Curse == DungeonTrials.Curse.None ? "" : $" <color=#DB8CF2>· {state.Curse}</color>")}</size>";
                if (Time.time >= state.NextRing && distance < 40f)
                {
                    state.NextRing = Time.time + 1.5f;
                    KeystoneVisuals.Ring(character.transform.position + Vector3.up * .1f, 1.4f, ColorOf(state.Traits));
                }
                if (state.Announced || distance > 30f || npc?.CurrentAggroTarget == null && GameData.PlayerControl?.CurrentTarget != character) continue;
                state.Announced = true;
                UpdateSocialLog.LogAdd($"{Rank(state.Traits)}: {own ?? DungeonClear.BossName(npc)}. {Explain(state.Traits)}{(state.Curse == DungeonTrials.Curse.None ? "" : $" {state.Curse}: {EnemyCurses.DescribeOne(state.Curse)}")}", "yellow");
            }
        }

        // --- Traits (on the game that runs the enemy) -----------------------------------------------------------------

        private static bool Frenzied(Character character, State state) => (state.Traits & Trait.Frenzied) != 0
            && character.MyStats.CurrentHP < character.MyStats.CurrentMaxHP * FrenzyBelow;

        private static void BeforePhysical(Character __instance, ref int __0, Character __3, ref int __6) => Change(__instance, __3, ref __0, ref __6, false);
        private static void BeforeMagic(Character __instance, ref int __0, Character __3, ref int __5) => Change(__instance, __3, ref __0, ref __5, true);

        private static void Change(Character target, Character attacker, ref int damage, ref int baseDamage, bool magic)
        {
            if (!owner || damage <= 0 || TierBossMechanics.Resolving) return;
            BossLinks.Change(target, attacker, ref damage, ref baseDamage, magic);
            float vow = attacker != target ? RaidVows.DamageFactor(attacker) * RaidScaling.DamageFactor(attacker) : 1f;
            if (vow != 1f)
            {
                damage = Math.Max(1, Mathf.RoundToInt(damage * vow));
                baseDamage = Mathf.RoundToInt(baseDamage * vow);
            }
            if (Living.Count == 0) return;
            if (attacker != null && attacker != target && Living.TryGetValue(attacker, out var champion))
            {
                float factor = ((champion.Traits & Trait.World) != 0 ? WorldBoss.Damage : (champion.Traits & Trait.Secret) != 0 ? SecretBosses.Damage : Damage) * champion.Power * (Frenzied(attacker, champion) ? FrenzyDamage : 1f);
                damage = Mathf.RoundToInt(damage * factor);
                baseDamage = Mathf.RoundToInt(baseDamage * factor);
            }
            if (target == null || !Living.TryGetValue(target, out var warded) || warded.Ward <= 0f) return;
            float share = LevelSync.ShareOf(target), absorbed = Math.Min(warded.Ward / share, damage * WardAbsorb), left = 1f - absorbed / damage;
            warded.Ward = Math.Max(0f, warded.Ward - absorbed * share);
            damage = Math.Max(1, Mathf.RoundToInt(damage * left));
            baseDamage = Mathf.RoundToInt(baseDamage * left);
            if (warded.Ward > 0f || warded.WardBroken) return;
            warded.WardBroken = true;
            KeystoneVisuals.GroundPulse(target.transform.position, ColorOf(Trait.Warded), 2.5f, KeystoneParticles.Motion.Impact);
            UpdateSocialLog.LogAdd($"The champion's ward shatters!", "lightblue");
        }

        private static void AfterHit(Character __instance, int __0, Character __3)
        {
            if (Living.Count == 0 || !owner || __0 <= 0 || __3 == null || __3 == __instance || !__3.Alive || __instance == null || __instance.Invulnerable
                || TierBossMechanics.Resolving || !Living.TryGetValue(__3, out var state) || (state.Traits & Trait.Vampiric) == 0) return;
            __3.MyStats.HealMe(Math.Max(1, Mathf.RoundToInt(__3.MyStats.CurrentMaxHP * VampireHeal)));
        }

        private static void QuickenFrenzied(Stats __instance)
        {
            if (owner) RaidVows.Quicken(__instance);
            if (Living.Count > 0 && owner && __instance.Myself != null && Living.TryGetValue(__instance.Myself, out var state) && Frenzied(__instance.Myself, state))
                AttackDelay(__instance) *= FrenzyDelay;
        }

        // --- Rewards ----------------------------------------------------------------------------------------------------

        internal static void EnrichGold(Character defeated, LootTable loot)
        {
            loot.MyGold = Mathf.CeilToInt(loot.MyGold * (1f + ZoneJournal.MasteryGold(ZoneJournal.Masteries(defeated.gameObject.scene.name))));
            if (IsChampion(defeated)) loot.MyGold = Math.Max(1, loot.MyGold) * (IsWorld(defeated) ? 15 * GoldFactor : IsSecret(defeated) ? 4 * GoldFactor : GoldFactor);
        }

        // Called as the corpse is made. Dungeons with gear of their own raise their drop chances instead (DropChance).
        internal static void AddReward(LootTable loot, Character defeated)
        {
            if (!Living.TryGetValue(defeated, out var state)) return;
            if ((state.Traits & Trait.Secret) != 0) SecretBosses.AddRelic(loot, defeated);
            if ((state.Traits & Trait.Nemesis) != 0) { Nemesis.AddSpoils(loot, defeated); return; }
            if (state.Prefab != null && owner && !CoopInvites.Running)
            {
                SplitQueue.Add((state.Prefab, defeated.transform.position, defeated.transform.rotation, defeated.LastHitBy, LevelSync.RealLevel(defeated.MyStats),
                    Mathf.RoundToInt(defeated.MyStats.CurrentMaxHP / Health * SplitHealth)));
                state.Prefab = null;
            }
            if (DungeonLoot.HasTable(defeated.gameObject.scene.name) || loot.ActualDrops == null || loot.ActualDropsQual == null
                || loot.ActualDrops.Count != loot.ActualDropsQual.Count || (state.Traits & (Leaders | Trait.Secret | Trait.World)) == 0 && UnityEngine.Random.value >= (Patrols.Leads(defeated) ? Patrols.LeaderGear : OutdoorGearChance)) return;
            var slots = DungeonContracts.RewardSlots.Where(slot => slot != Item.SlotType.Aura && slot != Item.SlotType.Charm).ToArray();
            if (slots.Length == 0) return;
            int seed = UnityEngine.Random.Range(1, 100000);
            var item = AreaLoot.Any(defeated.gameObject.scene.name, HeroicRewards.ActiveTier, GameData.PlayerStats, seed, defeated.MyStats.Level, DungeonContracts.Grade.Easy)
                ?? DungeonContracts.RewardItem(GameData.PlayerStats, slots[UnityEngine.Random.Range(0, slots.Length)], seed, defeated.MyStats.Level);
            if (item == null) return;
            loot.ActualDrops.Add(item);
            loot.ActualDropsQual.Add(EquipmentFusion.CanFuse(item) ? EquipmentFusion.StandardQuality(1) : 1);
        }

        // The halves of a split champion hold nothing.
        internal static bool EmptySplit(LootTable loot, Character defeated)
        {
            if (!IsSplit(defeated.MyNPC)) return false;
            loot.ActualDrops?.Clear();
            loot.ActualDropsQual?.Clear();
            loot.MyGold = 0;
            return true;
        }

        private static void SpawnSplits()
        {
            foreach (var (prefab, at, facing, killer, level, health) in SplitQueue)
            {
                if (prefab == null) continue;
                KeystoneVisuals.GroundPulse(at, ColorOf(Trait.Splitting), 2.5f, KeystoneParticles.Motion.Impact);
                foreach (float side in new[] { -1.2f, 1.2f })
                {
                    var spot = at + facing * Vector3.right * side;
                    if (UnityEngine.AI.NavMesh.SamplePosition(spot, out var ground, 3f, UnityEngine.AI.NavMesh.AllAreas)) spot = ground.position;
                    var npc = UnityEngine.Object.Instantiate(prefab, spot, facing).GetComponent<NPC>();
                    if (npc == null) continue;
                    npc.GetComponent<Stats>().Level = level;
                    npc.InitNewNPC(new List<Transform>());
                    npc.DoNotLeaveCorpse = true;
                    Splits.Add(npc);
                    Seen.Add(npc.GetInstanceID());
                    NPCTable.LiveNPCs?.Add(npc);
                    NewSplits.Add((npc, killer, level, health, Time.time + 5f));
                }
            }
            SplitQueue.Clear();
        }

        // A frame or so later the game has set the halves up: weaken them and send them at the killer.
        private static void PrepareSplits()
        {
            for (int i = NewSplits.Count - 1; i >= 0; i--)
            {
                var (npc, killer, level, health, until) = NewSplits[i];
                var character = npc != null ? npc.GetComponent<Character>() : null;
                if (character == null || Time.time > until) { NewSplits.RemoveAt(i); continue; }
                if (character.MyNPC == null || character.MyStats == null || character.MyStats.CurrentMaxHP <= 0 || npc.NamePlate == null) continue;
                NewSplits.RemoveAt(i);
                character.MyStats.Level = level;
                ScaleHealth(character.MyStats, (float)health / character.MyStats.CurrentMaxHP);
                character.transform.localScale *= .75f;
                Experience(character) = -5 * level;
                if (killer != null && killer.Alive) npc.ForceAggroOn(killer);
            }
        }

        // --- Co-op ------------------------------------------------------------------------------------------------------

        // ErenshorCoop gives every enemy a number that is the same for everyone in the zone.
        private static int EntityOf(Component enemy)
        {
            if (entityType == null)
            {
                entityType = AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType("ErenshorCoop.Shared.Entity")).FirstOrDefault(type => type != null);
                entityId = entityType == null ? null : AccessTools.Field(entityType, "entityID");
            }
            var entity = entityType == null ? null : enemy.GetComponent(entityType);
            return entity == null || entityId == null ? -1 : Convert.ToInt32(entityId.GetValue(entity), CultureInfo.InvariantCulture);
        }

        // CHAMP|scene|number:traits,number:traits:curse...
        private static void Broadcast(string zone)
        {
            var list = Living.Where(pair => pair.Key != null && pair.Key.Alive).Select(pair => (Id: EntityOf(pair.Key), pair.Value.Traits, pair.Value.Curse)).Where(entry => entry.Id >= 0)
                .Select(entry => FormattableString.Invariant($"{entry.Id}:{(int)entry.Traits}{(entry.Curse == DungeonTrials.Curse.None ? "" : ":" + (int)entry.Curse)}")).ToArray();
            if (list.Length == 0) return;
            foreach (string friend in DungeonClear.PlayersHere(zone)) CoopTrade.SendZone(friend, "CHAMP", zone, string.Join(",", list));
        }

        internal static Dictionary<int, Trait> ReadList(string text)
        {
            var result = new Dictionary<int, Trait>();
            foreach (var entry in (text ?? "").Split(','))
            {
                var parts = entry.Split(':');
                if ((parts.Length == 2 || parts.Length == 3) && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)
                    && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int traits) && traits > 0 && traits < 512) result[id] = (Trait)traits;
            }
            return result;
        }

        internal static DungeonTrials.Curse CurseIn(string text, int id)
        {
            var parts = (text ?? "").Split(',').Select(entry => entry.Split(':')).FirstOrDefault(entry => entry.Length == 3 && entry[0] == id.ToString(CultureInfo.InvariantCulture));
            return parts != null && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int curse) && EnemyCurses.ForElites.Contains((DungeonTrials.Curse)curse)
                ? (DungeonTrials.Curse)curse : DungeonTrials.Curse.None;
        }

        internal static void Receive(string from, string[] parts)
        {
            var active = SceneManager.GetActiveScene();
            if (parts.Length < 3 || parts[1] != active.name || scene != active.handle || CoopDifficulty.CheckZoneOwner()) return;
            owner = false;
            var named = ReadList(parts[2]);
            if (named.Count == 0) return;
            foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
            {
                if (npc == null || npc.gameObject.scene != active || npc.SimPlayer) continue;
                var character = npc.GetComponent<Character>();
                if (character?.MyStats == null || character.MyNPC == null || !character.Alive || Living.ContainsKey(character)) continue;
                int id = EntityOf(npc);
                if (named.TryGetValue(id, out var traits)) Mark(character, traits, CurseIn(parts[2], id));
            }
        }
    }
}
