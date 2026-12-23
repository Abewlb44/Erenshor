using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    // worldboss=1 in the live test, in an outdoor zone: the whole hour of a world boss, with the clock moved along.
    internal static class WorldBossTest
    {
        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            var caster = player.Myself;
            var inventory = GameData.PlayerInv;
            var results = new List<int>();
            WorldBoss.Finished += (rank, _) => results.Add(rank);

            // The plan.
            for (int level = 5; level <= 35; level += 5) log($"  level {level}: {string.Join(", ", WorldBoss.ZonesFor(level))}");
            Check(Enumerable.Range(5, 31).All(level => WorldBoss.ZonesFor(level).Length >= 3), "every level has at least three zones");
            Check(Enumerable.Range(0, 200).Select(slot => WorldBoss.ZoneOf(slot, 35)).Distinct().Count() == WorldBoss.ZonesFor(35).Length, "every zone gets its turn");
            Check(WorldBoss.RoundTrips(), "the state of a fight survives its co-op message, and a damaged one is ignored");
            var pays = new[] { 1, 2, 3, 4 }.Select(rank => WorldBoss.RewardFor(rank, player.Level, player, tier)).ToArray();
            foreach (var pay in pays) log($"  reward {pay} (level needs {player.ExperienceToLevelUp})");
            Check(Enumerable.Range(0, 3).All(i => pays[i].Gold > pays[i + 1].Gold && pays[i].Experience > pays[i + 1].Experience && pays[i].Seals > pays[i + 1].Seals && pays[i].Essence > pays[i + 1].Essence && pays[i].Chest > pays[i + 1].Chest),
                "first, second and third place each get more than the next");

            // Move the clock to so many seconds before one and the same hour, even if a real one passes meanwhile.
            double target = (Math.Floor((DateTime.UtcNow - new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds / 3600d) + 2d) * 3600d;
            void Before(float seconds)
            {
                WorldBoss.Shift = 0;
                double clock = (DateTime.UtcNow - new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                WorldBoss.Shift = target - clock - seconds;
            }

            // Somewhere else, and missed.
            WorldBoss.Forget();
            Before(700f);
            WorldBoss.Paused = false;
            yield return new WaitForSecondsRealtime(.5f);
            Check(WorldBoss.Zone == null, "nothing yet eleven minutes before");
            string other = WorldBoss.ZonesFor(player.Level).First(zone => zone != scene);
            WorldBoss.Wanted = other;
            Before(599f);
            yield return new WaitForSecondsRealtime(.6f);
            Check(WorldBoss.Zone == other && WorldBoss.Until > 590f && WorldBoss.Until <= 600f, $"ten minutes before, it is announced for {other} ({WorldBoss.Until:0} s)");
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-worldboss-1-warning.png"));
            yield return new WaitForSecondsRealtime(.6f);
            Before(5f);
            yield return new WaitForSecondsRealtime(.6f);
            Check(WorldBoss.Zone == other && WorldBoss.Boss == null, "until the last second it waits elsewhere, and this zone stays quiet");
            Before(-1f);
            yield return new WaitForSecondsRealtime(.6f);
            Check(WorldBoss.Zone == null && WorldBoss.Boss == null && results.Count == 1 && results[0] == -1, "when the time is up and nobody came, it is not summoned");
            WorldBoss.Wanted = scene;
            yield return new WaitForSecondsRealtime(.6f);
            Check(WorldBoss.Zone == null && WorldBoss.Boss == null, "whoever arrives after that finds nothing");

            // Here.
            results.Clear();
            WorldBoss.Forget();
            WorldBoss.Wanted = scene;
            Before(400f);
            float until = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < until && WorldBoss.Boss == null) yield return null;
            var boss = WorldBoss.Boss;
            Check(boss != null && boss.Alive && Champions.IsWorld(boss) && WorldBoss.Until > 380f, $"it rises on arrival, with {WorldBoss.Until:0} s still on the clock");
            if (boss == null)
            {
                log($"  player level {player.Level}, site {WorldBoss.Site}");
                yield break;
            }
            until = Time.realtimeSinceStartup + 40f;
            while (Time.realtimeSinceStartup < until && (WorldBoss.Party == null || WorldBoss.Party.Count == 0 || WorldBoss.Party.Count(one => one.Ready) < WorldBoss.Party.Count)) yield return null;
            var party = WorldBoss.Party.ToArray();
            log($"{party.Count(one => one.Ready)} of {party.Length} Sims came: " + string.Join(", ", party.Select(one => $"{one.Sim.SimName} {one.Sim.Level} ({one.Share:P0})")));
            Check(party.Count(one => one.Ready) >= 10, "at least ten Sims come to fight");
            Stand(caster, WorldBoss.Site.Value + 24f * Vector3.ProjectOnPlane(caster.transform.position - WorldBoss.Site.Value, Vector3.up).normalized, WorldBoss.Site.Value);
            yield return new WaitForSecondsRealtime(1f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-worldboss-2-gathering.png"));
            yield return new WaitForSecondsRealtime(.4f);
            caster.Invulnerable = true;
            log($"{WorldBoss.FullNameIn(scene)}: a {DungeonClear.BossName(boss.MyNPC)}, level {boss.MyStats.Level}, {boss.MyStats.CurrentMaxHP:N0} health, {Champions.Height(boss):0.0} m tall, size {boss.transform.localScale.x:0.0}");
            Check(Champions.Height(boss) > 6f, "it is a giant");
            var xp = party.Where(one => one.Sim.MyAvatar != null).ToDictionary(one => one, one => (one.Sim.MyAvatar.MyStats.Level, one.Sim.MyAvatar.MyStats.CurrentExperience + one.Sim.MyAvatar.MyStats.CurrentAscensionXP));

            // The Sims do it themselves.
            float began = Time.time;
            long earlier = WorldBoss.Ranking().Sum(entry => entry.Damage);
            for (int i = 0; i < 6; i++)
            {
                yield return new WaitForSeconds(5f);
                if (i == 2) ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-worldboss-3-fight.png"));
                log($"  {Time.time - began:0} s: health {(float)boss.MyStats.CurrentHP / boss.MyStats.CurrentMaxHP:P1}, {WorldBoss.Ranking().Count} on the list, {party.Count(one => one.Body != null && one.Body.Alive)} Sims alive, on {(boss.MyNPC.CurrentAggroTarget != null ? boss.MyNPC.CurrentAggroTarget.MyStats.MyName : "nobody")}");
            }
            var ranking = WorldBoss.Ranking();
            long all = ranking.Sum(entry => entry.Damage);
            log("  " + string.Join(", ", ranking.Select(entry => $"{entry.Name} {(float)entry.Damage / all:P0}")));
            float share = (float)(all - earlier) / boss.MyStats.CurrentMaxHP;
            Check(ranking.Count(entry => entry.Name != player.MyName) >= 8, "at least eight Sims hurt it");
            Check(share > .05f && share < .2f, $"half a minute of Sims alone does a fitting part of its health ({share:P1}, about 10% expected)");
            Check(ranking.All(entry => entry.Name != player.MyName), "a player who only watches is not on the list");
            Check(party.Count(one => one.Body != null && one.Body.Alive) >= party.Length * 2 / 3, "most Sims are still standing");

            // The player joins in.
            int before = boss.MyStats.CurrentHP;
            long mine = WorldBoss.Ranking().Where(entry => entry.Name == player.MyName).Sum(entry => entry.Damage);
            int one1 = boss.MagicDamageMe(boss.MyStats.CurrentMaxHP / 25, true, GameData.DamageType.Magic, caster, 0f, 0), two2 = boss.DamageMe(boss.MyStats.CurrentMaxHP / 25, true, GameData.DamageType.Physical, caster, false, false, 0);
            int landed = Enumerable.Range(0, 40).Count(_ => boss.MagicDamageMe(1, true, GameData.DamageType.Magic, caster, 0f, 0) > 0);
            Check(landed >= 10, $"magic gets through to it ({landed} of 40)");
            log($"  hits returned {one1} and {two2}; invulnerable {boss.Invulnerable}, effects {string.Join(", ", boss.MyStats.StatusEffects.Where(effect => effect?.Effect != null).Select(effect => effect.Effect.SpellName))}, faction {boss.MyFaction}, shield {boss.MyStats.SpellShield}");
            yield return null;
            yield return null;
            long gained = WorldBoss.Ranking().Where(entry => entry.Name == player.MyName).Sum(entry => entry.Damage) - mine;
            Check(gained > 0 && gained <= before - boss.MyStats.CurrentHP + 1, $"the player's damage is counted once ({gained:N0} of {before - boss.MyStats.CurrentHP:N0} lost)");
            yield return new WaitForSecondsRealtime(.4f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-worldboss-4-ranking.png"));
            yield return new WaitForSecondsRealtime(.4f);

            // The time runs out: the fight goes on.
            Before(-1500f);
            yield return new WaitForSecondsRealtime(1f);
            Check(WorldBoss.Boss == boss && boss.Alive, "a fight that has begun is not cut off");

            // The end.
            Stand(caster, boss.transform.position + 6f * Vector3.ProjectOnPlane(caster.transform.position - boss.transform.position, Vector3.up).normalized, boss.transform.position);
            int gold = inventory.Gold, seals = DungeonContracts.SealsAt(HeroicRewards.ActiveTier), level0 = player.Level, xp0 = player.CurrentExperience + player.CurrentAscensionXP;
            int essence = CountOf(inventory, EquipmentEnchantments.Essence());
            for (int i = 0; i < 200 && boss != null && boss.Alive; i++) { if (i % 2 == 0) boss.MagicDamageMe(boss.MyStats.CurrentMaxHP / 10, true, GameData.DamageType.Magic, caster, 0f, 0); else boss.DamageMe(boss.MyStats.CurrentMaxHP / 10, true, GameData.DamageType.Physical, caster, false, false, 0); yield return null; }
            yield return new WaitForSecondsRealtime(1f);
            Check(results.Count == 1 && results[0] == 1, $"it falls, and the player did the most damage ({string.Join(",", results)})");
            var due = WorldBoss.RewardFor(1, LevelSync.KillLevel(player.Level), player, HeroicRewards.ActiveTier);
            log($"  gold +{inventory.Gold - gold}, seals +{DungeonContracts.SealsAt(HeroicRewards.ActiveTier) - seals}, essence +{CountOf(inventory, EquipmentEnchantments.Essence()) - essence}, level {level0} {xp0} -> {player.Level} {player.CurrentExperience}");
            Check(inventory.Gold > gold && DungeonContracts.SealsAt(HeroicRewards.ActiveTier) - seals == due.Seals && (player.Level > level0 || player.CurrentExperience + player.CurrentAscensionXP != xp0), "gold, seals and experience arrive");
            Check(CountOf(inventory, EquipmentEnchantments.Essence()) - essence == due.Essence || DungeonRuns.HasPay, "the items arrive, or wait when the bags are full");
            Check(GameObject.Find("Dungeon run chest") != null, "a treasure chest stands there");
            int learned = xp.Count(entry => entry.Key.Sim.MyAvatar != null && (entry.Key.Sim.MyAvatar.MyStats.Level > entry.Value.Level || entry.Key.Sim.MyAvatar.MyStats.CurrentExperience + entry.Key.Sim.MyAvatar.MyStats.CurrentAscensionXP > entry.Value.Item2));
            Check(learned >= party.Length / 2, $"the Sims share the experience ({learned} of {party.Length})");
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-worldboss-5-result.png"));
            yield return new WaitForSecondsRealtime(1f);
            Before(300f);
            yield return new WaitForSecondsRealtime(1f);
            Check(WorldBoss.Zone == null, "it does not rise twice in one hour");
            Check(party.All(one => one.Sim.MyAvatar == null || one.Sim.MyAvatar.enabled), "the Sims go back to their own business");
            WorldBoss.Paused = true;
            caster.Invulnerable = false;
        }

        // worldfx=1 or 2: the first or last six giants, each using its three moves, with a picture of the warning and of the hit.
        internal static IEnumerable<object> Moves(string scene, string home, int half, Action<string> log, Action<bool, string> Check)
        {
            var player = GameData.PlayerStats;
            var caster = player.Myself;
            Champions.Paused = ZoneEvents.Paused = true;
            WorldBoss.Forget();
            WorldBoss.Wanted = scene;
            WorldBoss.Shift = 0;
            double clock = (DateTime.UtcNow - new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            WorldBoss.Shift = (Math.Floor(clock / 3600d) + 2d) * 3600d - clock - 500d;
            WorldBoss.Paused = false;
            for (float until = Time.realtimeSinceStartup + 15f; Time.realtimeSinceStartup < until && WorldBoss.Boss == null;) yield return null;
            var boss = WorldBoss.Boss;
            Check(boss != null, "a giant to look at");
            if (boss == null) yield break;
            caster.Invulnerable = true;
            yield return new WaitForSeconds(6f);
            var fights = (System.Collections.IDictionary)HarmonyLib.AccessTools.Field(typeof(TierBossMechanics), "Fights").GetValue(null);
            var use = HarmonyLib.AccessTools.Method(typeof(TierBossMechanics), "Use", new[] { typeof(Character), typeof(string), typeof(TierBossMechanics.Ability), typeof(bool) });
            int used = 0;
            var bossHome = boss.transform.position;
            var stand = bossHome + 17f * Vector3.ProjectOnPlane(caster.transform.position - bossHome, Vector3.up).normalized;
            foreach (var (name, _) in WorldBoss.AllNames.Skip(half == 2 ? 6 : 0).Take(6))
            {
                WorldBoss.Rename(name);
                var kit = TierBossMechanics.KitOf(name);
                foreach (var ability in new[] { kit.First, kit.Second, kit.Final })
                {
                    if (!boss.Alive) break;
                    TierBossMechanics.Reset();
                    fights.Clear();
                    boss.MyStats.CurrentHP = boss.MyStats.CurrentMaxHP;
                    var agent = boss.GetComponent<NavMeshAgent>();
                    if (agent == null || !agent.Warp(bossHome)) boss.transform.position = bossHome;
                    Stand(caster, stand, bossHome);
                    yield return new WaitForSeconds(.6f);
                    boss.MyNPC.CurrentAggroTarget = caster;
                    use.Invoke(null, new object[] { boss, name, ability, false });
                    used++;
                    foreach (var fight in fights.Values) foreach (string next in new[] { "NextFirst", "NextSecond", "NextFinal" }) HarmonyLib.AccessTools.Field(fight.GetType(), next).SetValue(fight, Time.time + 60f);
                    float warning = ability.Move == TierBossMechanics.Move.Pool ? 1.5f : ability.Move == TierBossMechanics.Move.Mark ? 5f : ability.Move == TierBossMechanics.Move.Soak ? 4f : ability.Move >= TierBossMechanics.Move.Rally ? 5f
                        : ability.Move == TierBossMechanics.Move.Slam || ability.Move == TierBossMechanics.Move.Scatter ? 3f : 3.5f;
                    float began = Time.time;
                    string file = Path.Combine(home, $"ascendant-giant-{name.Replace(' ', '-')}-{ability.Name.Replace(' ', '-')}");
                    while (Time.time < began + Mathf.Min(1.8f, warning * .8f)) yield return null;
                    ScreenCapture.CaptureScreenshot(file + "-1.png");
                    if (ability.Channel) { yield return new WaitForSeconds(.3f); continue; }
                    while (Time.time < began + warning + .25f) yield return null;
                    ScreenCapture.CaptureScreenshot(file + "-2.png");
                    yield return new WaitForSeconds(.3f);
                }
            }
            Check(used == 18 && boss.Alive, $"all moves were shown ({used} of 18)");
            WorldBoss.Paused = true;
            WorldBoss.Forget();
            caster.Invulnerable = false;
        }

        private static int CountOf(Inventory inventory, Item item) => inventory.StoredSlots.Where(slot => slot != null && slot.MyItem == item).Sum(slot => slot.Quantity);

        private static void Stand(Character caster, Vector3 near, Vector3 look)
        {
            if (!NavMesh.SamplePosition(near, out var spot, 10f, NavMesh.AllAreas)) return;
            caster.transform.position = spot.position + .2f * Vector3.up;
            caster.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(look - caster.transform.position, Vector3.up) + .001f * Vector3.forward);
            Physics.SyncTransforms();
        }
    }
}
