using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // World bosses: ten minutes before every full hour a giant is announced in an outdoor zone that suits the player's level. It
    // rises as soon as the player is there, and the game's own Sims come to fight it. If nobody comes before the time is up, it
    // is not summoned; a fight that has begun goes on. The experience goes to everyone who was there; the three who did the most
    // damage get far more of everything else.
    // The hour and the zone follow from the clock, so a co-op party sees the same one without a message. In the zone its owner
    // runs the fight and tells the others how it stands; each game pays its own player.
    internal static class WorldBoss
    {
        internal const float Warning = 600f, RaidSeconds = 300f, Health = 60f, Damage = 1.8f, RaiderDamage = .25f, RaiderLoss = .05f, Range = 120f;
        internal const int Resistance = 30, Raiders = 14, MinimumLevel = 5;
        private const float Hour = 3600f;
        internal static readonly Color Tint = new Color(1f, .5f, .16f);

        private static readonly (string Name, string Title)[] Names =
        {
            ("Vorgath", "the Worldbreaker"), ("Ulmireth", "the Endless Hunger"), ("Kharzul", "Flame of the Last Day"), ("Ysmera", "the Drowned Queen"),
            ("Thornmaw", "Heart of the Wild"), ("Ozrakhan", "the Storm Tyrant"), ("Grimvald", "the Stone Colossus"), ("Nethyra", "Mother of Shadows"),
            ("Bol Tharok", "the Bone Mountain"), ("Seraxis", "the Fallen Star"), ("Morvekh", "the Plague Father"), ("Iskaldra", "the Winter Without End")
        };

        // The live test shows every giant's moves on one body.
        internal static void Rename(string name) { if (now != null) now.Name = name; }
        internal static bool IsName(string boss) => boss != null && Names.Any(entry => entry.Name == boss);
        internal static IEnumerable<(string Name, string Title)> AllNames => Names;

        internal sealed class Raider
        {
            internal SimPlayerTracking Sim;
            internal float Share, LastHit, SetUp, Hurt, HurtAt, Rest;
            internal Vector3 Stand;
            internal bool Ready;
            internal Character Body => Sim?.MyAvatar != null ? Sim.MyAvatar.GetComponent<Character>() : null;
        }

        private sealed class Rising
        {
            internal long Slot;
            internal string Scene, Name, Title;
            internal int Told = 4, Level;
            internal bool Hidden, Mine, Fought;
            internal Vector3? Site;
            internal Character Boss;
            internal float Left = 1f, Seen;
            internal int LastHealth, Counted;
            internal readonly List<Raider> Raiders = new List<Raider>();
            internal readonly Dictionary<string, long> Damage = new Dictionary<string, long>(StringComparer.Ordinal);
            internal GameObject Beam;
            internal string Full => $"{Name}, {Title}";
        }

        private static Rising now;
        private static string path;
        private static long done = -1;
        private static int handle, depth;
        private static float playerHit = -60f, nextStep, sendAt, ringAt, resultUntil;
        private static string[] result;
        private static GUIStyle line;
        // The live test moves the clock and chooses the zone.
        internal static double Shift;
        internal static string Wanted;
        internal static bool Paused;
        internal static event Action<int, bool> Finished;
        // Whose effect over time is doing damage now: the game does not pass it on.
        internal static Character Ticking;

        private static double Clock => (DateTime.UtcNow - new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds + Shift;

        internal static bool Here => now != null && now.Scene == SceneManager.GetActiveScene().name && (now.Mine || now.Seen > 0f) && now.Site != null;
        internal static Character Boss => now?.Boss;
        internal static Vector3? Site => now?.Site;
        internal static string Zone => now?.Scene;
        internal static long Slot => now?.Slot ?? -1;
        internal static IReadOnlyList<Raider> Party => now?.Raiders;
        internal static string NameIn(string scene) => now != null && now.Scene == scene ? now.Name : null;
        internal static string FullNameIn(string scene) => now != null && now.Scene == scene ? now.Full : null;
        // Seconds left to get there; negative afterwards.
        internal static float Until => now == null ? 0f : (float)(now.Slot * (double)Hour - Clock);

        // --- The clock ------------------------------------------------------------------------------------------------------

        // The outdoor zones with enemies of about this level. Five levels share a list, so friends of a similar level agree.
        internal static string[] ZonesFor(int level)
        {
            int band = Math.Max(1, level / 5 * 5);
            return TravelZones.All.Where(area => area.Kind == TravelZones.Category.World && area.MaxLevel >= band - 3 && area.MinLevel > 0 && area.MinLevel <= band + 4
                    && DungeonClear.IsOutdoor(area.Scene) && area.Scene != "Azynthi" && area.Scene != "ShiveringStep")
                .Select(area => area.Scene).OrderBy(scene => scene, StringComparer.Ordinal).ToArray();
        }

        internal static string ZoneOf(long slot, int level)
        {
            var zones = ZonesFor(level);
            return zones.Length == 0 ? null : zones[Mix(slot, 7) % zones.Length];
        }

        private static int Mix(long slot, int salt) => DungeonContracts.StableHash("world boss " + salt + ":" + slot.ToString(CultureInfo.InvariantCulture)) & int.MaxValue;

        private static Rising Plan(long slot, int level)
        {
            string zone = Wanted ?? ZoneOf(slot, level);
            var (name, title) = Names[Mix(slot, 3) % Names.Length];
            return zone == null ? null : new Rising { Slot = slot, Scene = zone, Name = name, Title = title };
        }

        internal static void Tick()
        {
            var player = GameData.PlayerStats;
            string profile = FusionTestSession.StoragePath(player);
            if (profile == null || GameData.InCharSelect) { Leave(); now = null; path = null; return; }
            string file = profile + ".world-boss-v1";
            if (path != file) { path = file; Leave(); now = null; result = null; done = Load(file); }
            if (Paused || player.Myself == null || player.Level < MinimumLevel) return;
            var scene = SceneManager.GetActiveScene();
            if (GameData.Zoning || handle != scene.handle) { Leave(); handle = scene.handle; if (GameData.Zoning) return; }

            double clock = Clock;
            long last = (long)Math.Floor(clock / Hour), wanted = (last + 1) * Hour - clock <= Warning ? last + 1 : -1;
            // A fight goes on until it is decided.
            bool fighting = now != null && now.Scene == scene.name && (now.Boss != null || !now.Mine && now.Seen > 0f && Time.time - now.Seen < 12f);
            if (now != null && !fighting && now.Slot != wanted) { Missed(scene.name); return; }
            if (now == null)
            {
                if (wanted <= done) return;
                now = Plan(wanted, player.Level);
                if (now == null) return;
            }
            Tell(scene.name);
            if (now.Scene != scene.name) return;
            if (CoopInvites.Running && !ZoneEvents.Owner) { Look(player.Myself); return; }
            now.Mine = true;
            if (Time.time >= nextStep) { nextStep = Time.time + .35f; Step(player, scene); }
            if (now?.Boss is Character boss) Follow(player, boss);
            if (now == null) return;
            Look(player.Myself);
            if (CoopInvites.Running && Time.time >= sendAt) { sendAt = Time.time + 2f; Broadcast(false); }
        }

        private static void Tell(string here)
        {
            float left = Until;
            int stage = now.Boss != null || now.Seen > 0f ? 0 : left > 300f ? 3 : left > 60f ? 2 : 1;
            if (stage >= now.Told) return;
            bool first = now.Told == 4;
            now.Told = stage;
            string zone = DungeonContracts.ZoneName(now.Scene), where = here == now.Scene ? $"here in {zone}" : $"in {zone}";
            string text = stage == 0 ? $"World boss: {now.Full}, has risen {where}!"
                : $"World boss: {now.Full}, stirs {where}. {(left > 90f ? $"{Mathf.CeilToInt(left / 60f)} minutes" : "One minute")} left to get there.";
            if (first && stage > 0) text += " It rises when you arrive, and the Sims come to fight it with you. If nobody comes in time, it sleeps on. Everyone there shares the experience, and the three who do the most damage get the best rewards.";
            UpdateSocialLog.LogAdd(text, "yellow");
            if (stage == 3 || stage == 0) TierBossMechanics.Announce(stage == 0 ? $"{now.Full}, has risen {where}!" : $"{now.Full}, stirs {where}: {Mathf.CeilToInt(left / 60f)} minutes to get there", Tint);
        }

        private static void Missed(string here)
        {
            if (Until <= 0f && now.Slot > done)
                UpdateSocialLog.LogAdd(now.Fought || now.Scene == here && now.Site != null ? $"{now.Name} returns to its sleep." : $"Nobody came to {DungeonContracts.ZoneName(now.Scene)} in time. {now.Name} sleeps on.", "yellow");
            Finish(-1);
        }

        // The zone is gone, or about to be: the giant keeps its wounds and everyone's damage for whoever comes back in time.
        private static void Leave()
        {
            depth = 0;
            if (now == null) return;
            foreach (var raider in now.Raiders) if (raider.Sim?.MyAvatar != null) Free(raider);
            now.Raiders.Clear();
            if (now.Beam != null) UnityEngine.Object.Destroy(now.Beam);
            now.Beam = null;
            now.Boss = null;
            now.Site = null;
            now.Mine = false;
            now.Seen = 0f;
        }

        private static void Finish(int rank)
        {
            if (now == null) return;
            // Not used up when the time ran out: a friend may still be fighting it, and joining them must count.
            if (rank >= 0) { done = Math.Max(done, now.Slot); Save(); }
            long slot = now.Slot;
            Leave();
            now = null;
            Finished?.Invoke(rank, slot >= 0);
        }

        private static long Load(string file)
        {
            try { return File.Exists(file) && long.TryParse(File.ReadAllText(file).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long slot) ? slot : -1; }
            catch (IOException) { return -1; }
        }

        private static void Save()
        {
            if (path != null) SaveFile.Write(path, done.ToString(CultureInfo.InvariantCulture));
        }

        internal static void Forget() { done = -1; Leave(); now = null; result = null; Save(); }

        // --- Rising and gathering (zone owner) --------------------------------------------------------------------------------

        private static void Step(Stats player, Scene scene)
        {
            if (now.Site == null)
            {
                if (!player.Myself.Alive || !ZoneEvents.FindSite(player.Myself.transform.position, out var site)) return;
                now.Site = site;
                Muster(player);
                UpdateSocialLog.LogAdd($"Sims arrive from every corner of the realm and gather {ZoneEvents.Where(site, player.Myself.transform.position)}.", "yellow");
            }
            if (now.Boss == null) Rise(player, scene);
            else Soften(now.Boss.MyStats);
            Arrange(scene.name);
        }

        // Sims of a fitting level that are free: those already in the zone first.
        private static void Muster(Stats player)
        {
            var sims = GameData.SimMngr?.Sims;
            if (sims == null) return;
            var chosen = sims.Where(sim => sim != null && sim.simIndex >= 0 && !sim.InTutorial && !sim.IsGMCharacter && !sim.Grouped && !sim.inRaid && !sim.seekingPlayer
                    && !GameData.SimMngr.IsSimGrouped(sim))
                .OrderBy(sim => Math.Max(0, Math.Abs(sim.Level - player.Level) - 3)).ThenBy(sim => sim.MyAvatar != null ? 0 : 1).ThenBy(_ => UnityEngine.Random.value).Take(Raiders).ToArray();
            var weights = chosen.Select(_ => UnityEngine.Random.Range(.5f, 1.6f)).ToArray();
            float sum = Mathf.Max(.01f, weights.Sum());
            for (int i = 0; i < chosen.Length; i++)
                now.Raiders.Add(new Raider { Sim = chosen[i], Share = weights[i] / sum, Stand = ZoneEvents.Around(now.Site.Value, i * 360f / chosen.Length, 13f + i % 3 * 2.5f) });
        }

        // One arrives at a time and joins the fight.
        private static void Arrange(string zone)
        {
            bool called = false;
            foreach (var raider in now.Raiders)
            {
                var body = raider.Body;
                if (body == null)
                {
                    if (called || Time.time < raider.SetUp) continue;
                    called = true;
                    raider.SetUp = Time.time + 12f;
                    raider.Ready = false;
                    GameData.SimMngr.SpawnMeInPlayerZone(raider.Sim, zone, raider.Stand, true);
                    KeystoneVisuals.GroundPulse(raider.Stand, new Color(.5f, .75f, 1f), 1.6f, KeystoneParticles.Motion.Impact);
                    continue;
                }
                var sim = raider.Sim.MyAvatar;
                if (!body.Alive || body.MyStats == null || body.MyNPC == null || !sim.IsFullyLoaded) continue;
                if (!raider.Ready)
                {
                    raider.Ready = true;
                    if (Vector3.Distance(body.transform.position, raider.Stand) > 6f) Warp(body, raider.Stand);
                }
                if (now.Boss == null)
                {
                    // Waiting: the Sim's own errands stand still.
                    sim.enabled = false;
                    if (body.MyNPC.CurrentAggroTarget == null) body.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(now.Site.Value - body.transform.position, Vector3.up) + .001f * Vector3.forward);
                }
                else
                {
                    sim.enabled = true;
                    sim.IgnoreAllCombat = false;
                    if (sim.TimeOnTask < 600f) sim.TimeOnTask = 600f;
                    if (Vector3.Distance(body.transform.position, now.Boss.transform.position) > 60f) Warp(body, raider.Stand);
                    if (body.MyNPC.CurrentAggroTarget != now.Boss) body.MyNPC.ForceAggroOn(now.Boss);
                    // They look after each other.
                    if (body.MyStats.CurrentHP < body.MyStats.CurrentMaxHP) body.MyStats.HealMe(Math.Max(1, body.MyStats.CurrentMaxHP / 80));
                }
            }
        }

        private static void Warp(Character body, Vector3 at)
        {
            var agent = body.GetComponent<NavMeshAgent>();
            if (agent == null || !agent.enabled || !agent.Warp(at)) body.transform.position = at;
        }

        private static void Free(Raider raider)
        {
            var sim = raider.Sim.MyAvatar;
            sim.enabled = true;
            sim.TimeOnTask = Mathf.Min(sim.TimeOnTask, 120f);
            var npc = sim.GetComponent<NPC>();
            if (npc != null && now?.Boss != null && npc.CurrentAggroTarget == now.Boss) npc.CurrentAggroTarget = null;
        }

        private static void Rise(Stats player, Scene scene)
        {
            var pool = ZoneEvents.Recruits(scene.name, player);
            if (pool.Count == 0) pool = ZoneEvents.Recruits(scene.name, player, wounded: true);
            if (pool.Count == 0) return;
            // Only stronger enemies than the player should meet live here: the weakest of them, then.
            int limit = player.Level + 3, strongest = pool.Any(npc => npc.GetComponent<Stats>().Level <= limit)
                ? pool.Where(npc => npc.GetComponent<Stats>().Level <= limit).Max(npc => npc.GetComponent<Stats>().Level) : pool.Min(npc => npc.GetComponent<Stats>().Level);
            var chosen = pool.Where(npc => npc.GetComponent<Stats>().Level <= strongest && npc.GetComponent<Stats>().Level >= strongest - 1).OrderByDescending(npc => npc.GetComponent<Stats>().CurrentMaxHP).First();
            var character = chosen.GetComponent<Character>();
            Warp(character, now.Site.Value);
            ZoneEvents.StayAt(chosen, now.Site.Value);
            Champions.Promote(character, Champions.Trait.World | Champions.Trait.Frenzied, Health);
            Soften(character.MyStats);
            now.Boss = character;
            now.Level = LevelSync.RealLevel(character.MyStats);
            character.MyStats.CurrentHP = Math.Max(1, Mathf.RoundToInt(character.MyStats.CurrentMaxHP * Mathf.Clamp(now.Left, .02f, 1f)));
            now.LastHealth = character.MyStats.CurrentHP;
            now.Counted = 0;
            foreach (var raider in now.Raiders) raider.LastHit = Time.time;
            KeystoneVisuals.GroundPulse(now.Site.Value, Tint, 9f, KeystoneParticles.Motion.Impact);
            KeystoneVisuals.BossBurst(KeystoneVisuals.ElementOf(now.Title, now.Name), now.Site.Value, 2.4f);
        }

        // Heroic Tiers multiply an enemy's resistances until no spell gets through. Everyone has a part in this fight.
        private static void Soften(Stats stats)
        {
            if (stats == null || Math.Max(Math.Max(stats.BaseMR, stats.BaseER), Math.Max(stats.BasePR, stats.BaseVR)) <= Resistance) return;
            stats.BaseMR = Math.Min(stats.BaseMR, Resistance);
            stats.BaseER = Math.Min(stats.BaseER, Resistance);
            stats.BasePR = Math.Min(stats.BasePR, Resistance);
            stats.BaseVR = Math.Min(stats.BaseVR, Resistance);
            stats.CalcStats();
        }

        // --- The fight --------------------------------------------------------------------------------------------------------

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.ReduceHP)), prefix: new HarmonyMethod(typeof(WorldBoss), nameof(Spare)) { priority = Priority.Last });
            foreach (string name in new[] { nameof(Character.DamageMe), nameof(Character.MagicDamageMe), nameof(Character.BleedDamageMe) })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), name),
                    prefix: new HarmonyMethod(typeof(WorldBoss), name == nameof(Character.BleedDamageMe) ? nameof(BeforeBleed) : nameof(BeforeHit)),
                    postfix: new HarmonyMethod(typeof(WorldBoss), name == nameof(Character.BleedDamageMe) ? nameof(AfterBleed) : nameof(AfterHit)));
        }

        private static bool Struck(Character target) => now?.Boss is Character boss && target == boss;

        // The Sims together would need five minutes on their own, whatever the tier: each hit counts for the time since the last.
        private static void BeforeHit(Character __instance, ref int __0, Character __3, out int __state)
        {
            __state = -1;
            if (now?.Boss is null) return;
            if (__instance != now.Boss || depth++ > 0) return;
            __state = __instance.MyStats.CurrentHP;
            Measure(__instance, __3, ref __0);
        }

        // Neither less nor much more than their part, with pets and effects over time.
        private static void Measure(Character giant, Character attacker, ref int damage)
        {
            if (attacker == null) attacker = Ticking;
            if (attacker == null || damage <= 0) return;
            if (attacker.Master != null) attacker = attacker.Master;
            var raider = now.Raiders.FirstOrDefault(one => one.Body == attacker);
            if (raider == null) return;
            float since = Mathf.Min(4f, Time.time - raider.LastHit);
            raider.LastHit = Time.time;
            float exact = giant.MyStats.CurrentMaxHP * raider.Share * since / RaidSeconds + raider.Rest;
            int part = Mathf.FloorToInt(exact);
            raider.Rest = exact - part;
            // Weaknesses can still make the blow heavier on its way: the limit holds where health is taken.
            allowed = part + part / 2;
            damage = Math.Max(1, Math.Min(Math.Max(damage, part), allowed));
        }
        private static int allowed = -1;

        private static void AfterHit(Character __instance, Character __3, int __state) => Count(__instance, __3, __state);

        // The gathered Sims stand up to the giant and to whatever else lives there.
        // Applied where health is taken, after everything that makes a blow heavier on a Heroic Tier.
        private static void Spare(Stats __instance, ref int __0)
        {
            if (now?.Boss is null || __0 <= 0 || __instance == null || !(__instance.Myself is Character target)) return;
            if (target == now.Boss)
            {
                if (allowed < 0) return;
                __0 = Math.Min(__0, allowed);
                allowed -= __0;
                return;
            }
            var raider = now.Raiders.FirstOrDefault(one => one.Body == target);
            if (raider == null) return;
            // On the highest tiers many blows land at once: together they take no more than this much a second.
            float full = target.MyStats.CurrentMaxHP;
            raider.Hurt = Mathf.Max(0f, raider.Hurt - full * RaiderLoss * (Time.time - raider.HurtAt));
            raider.HurtAt = Time.time;
            __0 = Mathf.RoundToInt(Mathf.Clamp(__0 * RaiderDamage, 0f, Mathf.Max(0f, full * .1f - raider.Hurt)));
            raider.Hurt += __0;
        }

        private static void BeforeBleed(Character __instance, ref int __0, Character __2, out int __state)
        {
            __state = -1;
            if (now?.Boss is null) return;
            if (__instance != now.Boss || depth++ > 0) return;
            __state = __instance.MyStats.CurrentHP;
            Measure(__instance, __2, ref __0);
        }
        private static void AfterBleed(Character __instance, Character __2, int __state) => Count(__instance, __2, __state);


        private static void Count(Character target, Character attacker, int before)
        {
            if (!Struck(target)) return;
            depth = Math.Max(0, depth - 1);
            if (before < 0) return;
            allowed = -1;
            int lost = before - Math.Max(0, target.MyStats.CurrentHP);
            if (lost <= 0) return;
            if (attacker == null) attacker = Ticking;
            if (!(NameOf(attacker) is string name)) return;
            now.Counted += lost;
            // A guard or another creature of the zone that joins in earns no place.
            var striker = attacker.Master != null ? attacker.Master : attacker;
            if (striker.MyNPC != null && !striker.MyNPC.SimPlayer && DungeonClear.Combatant(striker.MyNPC)) return;
            if (name == GameData.PlayerStats?.MyName) playerHit = Time.time;
            Credit(name, lost);
        }

        // A companion's damage counts for its owner.
        private static string NameOf(Character attacker)
        {
            if (attacker == null) return null;
            if (attacker.Master != null) attacker = attacker.Master;
            return attacker == now.Boss ? null : attacker.MyNPC != null && attacker.MyNPC.SimPlayer ? attacker.MyNPC.NPCName : attacker.MyStats?.MyName;
        }

        private static void Credit(string name, long amount)
        {
            now.Damage.TryGetValue(name, out long total);
            now.Damage[name] = total + amount;
        }

        private static void Follow(Stats player, Character boss)
        {
            depth = 0;
            allowed = -1;
            if (boss == null || boss.MyStats == null) { now.Boss = null; return; }
            int health = boss.Alive ? boss.MyStats.CurrentHP : 0, lost = now.LastHealth - health;
            // Whatever no hit accounts for is the player's, if the player is fighting.
            if (lost > now.Counted && Time.time - playerHit < 10f) Credit(player.MyName, lost - now.Counted);
            now.LastHealth = health;
            now.Counted = 0;
            now.Left = Mathf.Clamp01((float)health / Math.Max(1, boss.MyStats.CurrentMaxHP));
            now.Fought |= now.Left < 1f;
            now.Site = boss.transform.position;
            if (!boss.Alive) Fell();
        }

        internal static List<(string Name, long Damage)> Ranking() => now == null ? new List<(string, long)>()
            : now.Damage.Where(entry => entry.Value > 0).OrderByDescending(entry => entry.Value).ThenBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => (entry.Key, entry.Value)).ToList();

        private static int RankOf(string name, List<(string Name, long Damage)> ranking) => ranking.FindIndex(entry => entry.Name == name) + 1;

        private static void Fell()
        {
            if (CoopInvites.Running) { Broadcast(true); Broadcast(true); }
            var ranking = Ranking();
            // Everyone who took part learns from it.
            foreach (var raider in now.Raiders)
                if (raider.Body is Character body && body != null && body.Alive && body.MyStats != null)
                    body.MyStats.EarnedXP(Math.Max(1, Mathf.RoundToInt(body.MyStats.ExperienceToLevelUp * Shares[Place(RankOf(raider.Sim.SimName, ranking))])));
            foreach (var mate in GameData.GroupMembers ?? new SimPlayerTracking[0])
                if (mate?.MyAvatar != null && mate.MyAvatar.GetComponent<Character>() is Character body && body.Alive && body.MyStats != null)
                    body.MyStats.EarnedXP(Math.Max(1, Mathf.RoundToInt(body.MyStats.ExperienceToLevelUp * Shares[Place(RankOf(mate.SimName, ranking))])));
            Reward(ranking);
        }

        // --- Rewards (each player's own game) ------------------------------------------------------------------------------------

        internal static readonly float[] Shares = { .25f, .2f, .16f, .1f };
        // First, second, third, everyone else.
        internal static int Place(int rank) => rank >= 1 && rank <= 3 ? rank - 1 : 3;

        internal static (int Gold, int Experience, int Seals, int Essence, int Materials, int Scrolls, int Pieces, int Fused, int Chest) RewardFor(int rank, int bossLevel, Stats player, int tier)
        {
            int place = Place(rank), level = Math.Max(1, Math.Min(player.Level, bossLevel + 5));
            float outgrown = (float)level / Math.Max(1, player.Level);
            return (Mathf.RoundToInt((100 + 25 * level) * (1f + .35f * tier) * new[] { 10f, 7f, 5f, 3f }[place]),
                Math.Max(1, Mathf.RoundToInt(player.ExperienceToLevelUp * Shares[place] * outgrown * outgrown)),
                new[] { 12, 9, 7, 4 }[place], new[] { 30, 22, 16, 8 }[place] + 2 * tier, new[] { 6, 4, 3, 1 }[place] + tier / 2,
                new[] { 3, 2, 1, 0 }[place], new[] { 3, 2, 2, 1 }[place], new[] { 5, 4, 3, 1 }[place], new[] { 4, 3, 2, 1 }[place]);
        }

        internal static List<(Item Item, int Count)> ItemsFor(int rank, string zone, int bossLevel, Stats player, int tier, long seed)
        {
            var pay = RewardFor(rank, bossLevel, player, tier);
            var items = new List<(Item, int)>();
            var slots = DungeonContracts.RewardSlots.Where(slot => slot != Item.SlotType.Aura && slot != Item.SlotType.Charm).OrderBy(slot => DungeonContracts.StableHash(seed + ":" + slot) & int.MaxValue).ToArray();
            foreach (var slot in slots)
            {
                if (items.Count == pay.Pieces) break;
                var item = AreaLoot.Piece(zone, slot, tier, player, seed + (int)slot, Math.Min(player.Level, bossLevel + 5), DungeonContracts.Grade.Veteran);
                if (item != null && items.All(entry => entry.Item1 != item)) items.Add((item, EquipmentFusion.CanFuse(item) ? EquipmentFusion.StandardQuality(pay.Fused) : 1));
            }
            // An area that drops too little for the class adds ordinary items of the level.
            foreach (var slot in slots)
            {
                if (items.Count == pay.Pieces) break;
                var item = DungeonContracts.RewardItem(player, slot, seed + (int)slot, Math.Min(player.Level, bossLevel + 5));
                if (item != null && items.All(entry => entry.Item1 != item)) items.Add((item, EquipmentFusion.CanFuse(item) ? EquipmentFusion.StandardQuality(pay.Fused) : 1));
            }
            items.AddRange(AreaRewards.Stats(zone).Take(pay.Scrolls).Select(stat => (FusionGameplay.ContractStatScroll(stat, tier), 1)));
            items.Add((EquipmentEnchantments.Essence(), pay.Essence));
            items.Add((EquipmentEnchantments.Material(EquipmentEnchantments.ContractMaterial(tier)), pay.Materials));
            return items;
        }

        private static void Reward(List<(string Name, long Damage)> ranking)
        {
            var player = GameData.PlayerStats;
            var inventory = GameData.PlayerInv;
            var rising = now;
            int rank = RankOf(player.MyName, ranking);
            float total = Mathf.Max(1f, ranking.Sum(entry => (float)entry.Damage));
            string Row(int place) => $"{place}. {ranking[place - 1].Name} · {ranking[place - 1].Damage / total:P0}";
            var rows = Enumerable.Range(1, Math.Min(3, ranking.Count)).Select(Row).ToList();
            if (rank > 3) rows.Add(Row(rank));
            bool near = inventory != null && rising.Site != null && Vector3.Distance(player.Myself.transform.position, rising.Site.Value) <= Range;
            UpdateSocialLog.LogAdd($"{rising.Full}, has fallen! Most damage: {string.Join(", ", rows.Take(3))}.", "yellow");
            if (!near || rising.Slot <= done)
            {
                if (!near) UpdateSocialLog.LogAdd("You were too far away to share in the reward.", "yellow");
                Finish(0);
                return;
            }
            int tier = HeroicRewards.ActiveTier, level = LevelSync.KillLevel(rising.Level);
            var pay = RewardFor(rank, level, player, tier);
            var items = ItemsFor(rank, rising.Scene, level, player, tier, rising.Slot * 31 + UnityEngine.Random.Range(0, 1000));
            items.RemoveAll(entry => entry.Item == null);
            string given = string.Join(", ", items.Select(entry => entry.Item.Stackable ? $"{entry.Count} {entry.Item.ItemName}" : DungeonContracts.RankedName(entry.Item, entry.Count)));
            // No room: it waits with the dungeon run rewards.
            bool held = !DungeonContracts.Give(inventory, items, out _);
            if (held) DungeonRuns.Hold(items);
            inventory.Gold += pay.Gold;
            inventory.UpdatePlayerInventory();
            DungeonContracts.AddSeals(pay.Seals, tier);
            if (player.Myself.Alive) DungeonRuns.PlaceChest(pay.Chest);
            result = new[] { $"{rising.Name} has fallen" + (rank > 0 ? $" · you came {Ordinal(rank)}" : "") }.Concat(rows).ToArray();
            resultUntil = Time.unscaledTime + 40f;
            TierBossMechanics.Announce(rank >= 1 && rank <= 3 ? $"{rising.Name} has fallen! You came {Ordinal(rank)}." : $"{rising.Name} has fallen!", ClearanceCoffer.Shine[pay.Chest]);
            UpdateSocialLog.LogAdd($"World boss reward{(rank > 0 ? $" for {Ordinal(rank)} place" : "")}: {pay.Gold:N0} gold, {pay.Experience:N0} experience, {DungeonContracts.SealName(pay.Seals, tier)}, {given}."
                + (held ? " Your bags are full: the items wait in the reward window." : ""), "yellow");
            // Last: a new level changes what the rest is based on.
            player.EarnedXP(pay.Experience);
            Finish(Math.Max(0, rank));
        }

        internal static string Ordinal(int rank) => rank + (rank % 100 / 10 == 1 ? "th" : rank % 10 == 1 ? "st" : rank % 10 == 2 ? "nd" : rank % 10 == 3 ? "rd" : "th");

        // --- Looks ----------------------------------------------------------------------------------------------------------------

        private static void Look(Character me)
        {
            if (now.Site == null) return;
            if (now.Beam == null) now.Beam = ZoneEvents.LightBeam(now.Site.Value, Tint, "Ascendant world boss");
            if (now.Beam != null) now.Beam.transform.position = now.Site.Value;
            if (Time.time < ringAt || Vector3.Distance(me.transform.position, now.Site.Value) > 100f) return;
            ringAt = Time.time + 1.6f;
            KeystoneVisuals.Ring(now.Site.Value + Vector3.up * .1f, now.Boss == null && now.Mine ? 9f : 4f, Tint);
        }

        private static bool Shown => !GameData.Zoning && !GameData.InCharSelect && GameData.PlayerStats?.Myself != null
            && (result != null && Time.unscaledTime < resultUntil || now != null && !now.Hidden);
        private static bool Results => result != null && Time.unscaledTime < resultUntil;
        private static bool Fighting => now != null && now.Scene == SceneManager.GetActiveScene().name && (now.Boss != null || !now.Mine && now.Seen > 0f && now.Left < 1f);

        private static Rect Panel
        {
            get
            {
                float width = Mathf.Min(400, Screen.width - 24), height = Results ? 38f + 18f * (result.Length - 1) : Fighting ? 126f : 58f;
                return new Rect((Screen.width - width) / 2f, ZoneEvents.PanelBottom + 6f, width, height);
            }
        }

        internal static float PanelBottom => Shown ? Panel.yMax : ZoneEvents.PanelBottom;
        internal static bool Covers(Vector2 mouse) => Shown && Panel.Contains(new Vector2(mouse.x, Screen.height - mouse.y));

        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (!Shown) return;
            line ??= new GUIStyle(theme.Column) { wordWrap = false, clipping = TextClipping.Clip };
            var panel = Panel;
            skin.Panel(panel);
            GUI.BeginGroup(new Rect(panel.x + 12, panel.y + 6, panel.width - 24, panel.height - 12));
            var tint = GUI.contentColor;
            try
            {
                float width = panel.width - 24;
                void Title(string text, float room)
                {
                    GUI.contentColor = Color.Lerp(Tint, Color.white, .35f);
                    GUI.Label(new Rect(0, 0, width - room, 24), text, theme.RowName);
                    GUI.contentColor = tint;
                }
                void Row(int index, string text, bool mine, float top)
                {
                    if (mine) GUI.contentColor = AtlasBoardSkin.Gold;
                    GUI.Label(new Rect(0, top + 18f * index, width, 18), text, line);
                    GUI.contentColor = tint;
                }
                string me = GameData.PlayerStats.MyName;
                if (Results)
                {
                    Title(result[0], 56);
                    if (GUI.Button(new Rect(width - 52, 0, 52, 22), "Close", theme.Tab)) { result = null; return; }
                    for (int i = 1; i < result.Length; i++) Row(i - 1, result[i], result[i].Contains($". {me} ·"), 26);
                    return;
                }
                if (Fighting)
                {
                    Title(now.Full, 110);
                    GUI.Label(new Rect(width - 106, 0, 50, 24), now.Left.ToString("P0", CultureInfo.InvariantCulture), theme.ResourceAmount);
                    if (GUI.Button(new Rect(width - 52, 0, 52, 22), "Hide", theme.Tab)) now.Hidden = true;
                    GUI.DrawTexture(new Rect(0, 27, width, 8), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, new Color(0f, 0f, 0f, .55f), 0, 0);
                    GUI.DrawTexture(new Rect(0, 27, width * now.Left, 8), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, Tint, 0, 0);
                    var ranking = Ranking();
                    float total = Mathf.Max(1f, ranking.Sum(entry => (float)entry.Damage));
                    int mine = RankOf(me, ranking);
                    for (int i = 0; i < Math.Min(3, ranking.Count); i++) Row(i, $"{i + 1}. {ranking[i].Name} · {ranking[i].Damage / total:P0}", i + 1 == mine, 39);
                    Row(3, mine == 0 ? "You have not hit it yet." : mine > 3 ? $"{mine}. {me} · {ranking[mine - 1].Damage / total:P0}" : "You are among the best three.", mine > 0, 39);
                    return;
                }
                bool here = now.Scene == SceneManager.GetActiveScene().name;
                Title(now.Full, 56);
                if (GUI.Button(new Rect(width - 52, 0, 52, 22), "Hide", theme.Tab)) now.Hidden = true;
                int left = Mathf.Max(0, Mathf.CeilToInt(Until));
                string when = here ? "rises now" : $"{left / 60}:{left % 60:00} left to get there";
                string where = here && now.Site != null ? ZoneEvents.Where(now.Site.Value, GameData.PlayerStats.Myself.transform.position) : here ? "in this zone" : DungeonContracts.ZoneName(now.Scene);
                GUI.Label(new Rect(0, 26, width, 18), $"World boss · {when} · {where}", line);
            }
            finally { GUI.contentColor = tint; GUI.EndGroup(); }
        }

        // --- Co-op ------------------------------------------------------------------------------------------------------------------

        // WORLD|scene|slot|name|title|level|health left|won|x|y|z|name~damage,name~damage...
        private static void Broadcast(bool won)
        {
            string text = Write(won);
            foreach (string friend in DungeonClear.PlayersHere(now.Scene)) CoopTrade.SendZone(friend, "WORLD", now.Scene, text);
        }

        private static string Write(bool won)
        {
            var at = now.Site ?? Vector3.zero;
            string F(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
            var ranking = Ranking();
            // The players' own places matter to them, the Sims' only at the top.
            var told = ranking.Take(3).Concat(ranking.Skip(3).Where(entry => now.Raiders.All(raider => raider.Sim.SimName != entry.Name))).ToList();
            var others = ranking.Except(told).ToList();
            var rows = told.Concat(others).Take(12).Select(entry => Uri.EscapeDataString(entry.Name) + "~" + entry.Damage.ToString(CultureInfo.InvariantCulture));
            return string.Join("|", now.Slot.ToString(CultureInfo.InvariantCulture), Uri.EscapeDataString(now.Name), Uri.EscapeDataString(now.Title), now.Level.ToString(CultureInfo.InvariantCulture),
                F(now.Left), won ? "1" : "0", F(at.x), F(at.y), F(at.z), string.Join(",", rows));
        }

        // Null when the message is damaged.
        private static Rising Read(string[] parts, out bool won)
        {
            won = false;
            if (parts.Length < 12) return null;
            float[] numbers = new float[5];
            int[] places = { 5, 6, 8, 9, 10 };
            for (int i = 0; i < places.Length; i++) if (!float.TryParse(parts[places[i]], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i])) return null;
            if (!long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long slot)) return null;
            won = parts[7] == "1";
            var read = new Rising
            {
                Slot = slot, Scene = parts[1], Name = Uri.UnescapeDataString(parts[3]), Title = Uri.UnescapeDataString(parts[4]), Level = Mathf.Clamp((int)numbers[0], 1, 100),
                Left = Mathf.Clamp01(numbers[1]), Site = new Vector3(numbers[2], numbers[3], numbers[4])
            };
            foreach (string row in parts[11].Split(','))
            {
                int at = row.LastIndexOf('~');
                if (at > 0 && long.TryParse(row.Substring(at + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out long amount)) read.Damage[Uri.UnescapeDataString(row.Substring(0, at))] = amount;
            }
            return read;
        }

        internal static bool RoundTrips()
        {
            var kept = now;
            try
            {
                now = new Rising { Slot = 61234, Scene = "Azure", Name = "Bol | Tharok", Title = "the Bone, Mountain", Level = 31, Left = .42f, Site = new Vector3(-3f, 2.5f, 90f) };
                Credit("A,b~c", 5000000000L);
                Credit("Second", 12);
                var told = now;
                var read = Read(("WORLD|Azure|" + Write(true)).Split('|'), out bool won);
                return won && read != null && read.Slot == told.Slot && read.Full == told.Full && read.Level == 31 && Mathf.Abs(read.Left - .42f) < .001f && Vector3.Distance(read.Site.Value, told.Site.Value) < .01f
                    && read.Damage.Count == 2 && read.Damage["A,b~c"] == 5000000000L && Read("WORLD|Azure|x|y".Split('|'), out _) == null;
            }
            finally { now = kept; }
        }

        internal static void Receive(string[] parts)
        {
            var scene = SceneManager.GetActiveScene();
            var player = GameData.PlayerStats;
            if (!CoopInvites.Running || parts.Length < 2 || parts[1] != scene.name || player?.Myself == null || path == null || CoopDifficulty.CheckZoneOwner()) return;
            var told = Read(parts, out bool won);
            if (told == null || told.Slot <= done) return;
            if (now == null || now.Slot != told.Slot || now.Scene != told.Scene)
            {
                Leave();
                now = told;
                now.Told = 0;
            }
            now.Name = told.Name;
            now.Title = told.Title;
            now.Level = told.Level;
            now.Left = told.Left;
            now.Site = told.Site;
            now.Seen = Time.time;
            if (!ReferenceEquals(now, told))
            {
                now.Damage.Clear();
                foreach (var entry in told.Damage) now.Damage[entry.Key] = entry.Value;
            }
            if (won) Reward(Ranking());
        }
    }
}
