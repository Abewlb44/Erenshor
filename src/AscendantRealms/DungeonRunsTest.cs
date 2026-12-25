using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // runs=1 in the live test, in a dungeon with several bosses: a timed run with stacked twists and a boss rush, start to end.
    internal static class DungeonRunsTest
    {
        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check, bool rushOnly)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            var finder = (DungeonFinder)AccessTools.Field(typeof(AscendantRealmsPlugin), "dungeonFinder").GetValue(plugin);
            var area = TravelZones.Find(scene);
            var caster = player.Myself;
            var setMask = AccessTools.PropertySetter(typeof(DungeonTwists), "Mask");
            string file = FusionTestSession.StoragePath(player) + ".dungeon-runs-v1";
            if (File.Exists(file)) File.Delete(file);
            DungeonRuns.Reload();
            if (LevelSync.IsOutgrown(scene)) LevelSync.Set(true);
            log($"{scene}: outgrown {LevelSync.IsOutgrown(scene)}, level sync {LevelSync.On}");

            Check(DungeonRuns.RoundTrips(), "a run survives its co-op message, and a damaged one is ignored");
            Check(DungeonRuns.MedalFor(60, 60, 90) == DungeonRuns.Medal.Gold && DungeonRuns.MedalFor(61, 60, 90) == DungeonRuns.Medal.Silver && DungeonRuns.MedalFor(91, 60, 90) == DungeonRuns.Medal.Bronze, "medals follow the clock");
            bool rises = true;
            foreach (DungeonRuns.Medal medal in new[] { DungeonRuns.Medal.Bronze, DungeonRuns.Medal.Silver, DungeonRuns.Medal.Gold })
                for (int count = 0; count <= 6; count++)
                {
                    var now = DungeonRuns.Pay(scene, DungeonRuns.Kind.Timed, tier, medal, count);
                    if (count > 0) rises &= now.Seals >= DungeonRuns.Pay(scene, DungeonRuns.Kind.Timed, tier, medal, count - 1).Seals && now.Essence > DungeonRuns.Pay(scene, DungeonRuns.Kind.Timed, tier, medal, count - 1).Essence;
                    if (medal > DungeonRuns.Medal.Bronze) rises &= now.Seals >= DungeonRuns.Pay(scene, DungeonRuns.Kind.Timed, tier, medal - 1, count).Seals;
                }
            Check(rises, "more twists and better medals never pay less");
            Check(!DungeonRuns.Runnable("Detention") && !DungeonRuns.Runnable("Azure") && DungeonRuns.Block(TravelZones.Find("Azure"), DungeonRuns.Kind.Timed) != null, "no runs outside dungeons");

            GameData.InCombat = true;
            Check(!finder.TryRun(player, area, DungeonRuns.Kind.Timed, 0, out string refused), "not in a fight: " + refused);
            GameData.InCombat = false;

            // A timed contract would keep the dungeon from being loaded again.
            ((List<DungeonContracts.Contract>)HarmonyLib.AccessTools.Field(typeof(DungeonContracts), "active").GetValue(null)).Clear();
            int all = DungeonTwists.MaskFor(scene);
            plugin.ShowRunsForTest(area, DungeonRuns.Kind.Timed, all);
            yield return new WaitForSecondsRealtime(1.2f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-runs-page.png"));
            yield return new WaitForSecondsRealtime(.7f);
            plugin.ShowFinderForTest(null);

            NPC[] Alive() => UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc)
                && npc.GetComponent<Character>() is Character one && one.Alive && one.MyStats != null && one.MyStats.CurrentHP > 0).ToArray();
            void Hit(Character foe, int turn)
            {
                foe.Invulnerable = false;
                int amount = foe.MyStats.CurrentMaxHP * 400;
                if (turn % 2 == 0) foe.MagicDamageMe(amount, true, GameData.DamageType.Magic, caster, 0f, amount); else foe.DamageMe(amount, true, GameData.DamageType.Physical, caster, false, false, 0);
            }
            IEnumerable<object> Start(DungeonRuns.Kind kind, int mask)
            {
                float calm = Time.realtimeSinceStartup + 30f;
                while (Time.realtimeSinceStartup < calm && (GameData.InCombat || GameData.Zoning)) { GameData.InCombat = false; yield return new WaitForSecondsRealtime(.3f); }
                int handle = SceneManager.GetActiveScene().handle;
                // The enemies left over keep attacking the test character.
                GameData.InCombat = false;
                bool ok = finder.TryRun(player, area, kind, mask, out string message);
                Check(ok, $"{DungeonRuns.Name(kind)} starts {message}");
                if (!ok) yield break;
                float until = Time.realtimeSinceStartup + 70f, from = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup < until && DungeonRuns.Stage == DungeonRuns.Phase.Travelling) yield return null;
                log($"  arrived after {Time.realtimeSinceStartup - from:0.0} s, {Vector3.Distance(caster.transform.position, area.Entrance):0} m from the entrance, {Alive().Length} enemies, {DungeonRuns.Rushable(SceneManager.GetActiveScene()).Count} bosses");
                Check(DungeonRuns.Stage == DungeonRuns.Phase.Countdown && SceneManager.GetActiveScene().name == scene && SceneManager.GetActiveScene().handle != handle, "the dungeon is loaded again and the countdown runs");
                Check(Vector3.Distance(caster.transform.position, area.Entrance) < 30f, "at the entrance");
                yield return null;
                yield return null;
                Check(DungeonTwists.Mask == mask, $"the chosen twists are on ({DungeonTwists.Names(DungeonTwists.Mask)})");
            }

            float limit;
            string left = null;
            int brutal = DungeonTwists.Bit(DungeonTwists.Twist.Brutal);
            if (!rushOnly)
            {
            // --- A timed run ------------------------------------------------------------------------------------------------
            foreach (var step in Start(DungeonRuns.Kind.Timed, all)) yield return step;
            if (DungeonRuns.Stage != DungeonRuns.Phase.Countdown) yield break;
            Check(DungeonRuns.Block(area, DungeonRuns.Kind.Rush) != null, "no second run beside it");
            limit = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < limit && DungeonRuns.Stage == DungeonRuns.Phase.Countdown) yield return null;
            var (gold, silver, _, _, _) = DungeonRuns.Now;
            var (bosses, trash) = DungeonClear.Size;
            log($"  {bosses} bosses and {trash} enemies: gold {gold:0} s, silver {silver:0} s");
            Check(DungeonRuns.Stage == DungeonRuns.Phase.Running && gold > 0f && silver > gold, "then the clock runs");
            yield return new WaitForSecondsRealtime(2.5f);

            // Twists add up. The same hits, with the twists off and on.
            var foe = Alive().Where(npc => !DungeonClear.Boss(npc, scene) && npc.GetComponent<Character>().MyStats.CurrentMaxHP > 0).Select(npc => npc.GetComponent<Character>()).First();
            // Small enough to stay under the game's cap for one hit: found by lowering it until half of it hurts half as much.
            int blow = 50;
            float Hurt(int mask, float health, int hits = 40)
            {
                setMask.Invoke(null, new object[] { mask });
                bool safe = caster.Invulnerable;
                caster.Invulnerable = false;
                int own = player.CurrentHP;
                double lost = 0;
                foe.MyStats.CurrentHP = Mathf.Max(1, Mathf.RoundToInt(foe.MyStats.CurrentMaxHP * health));
                for (int i = 0; i < hits; i++)
                {
                    player.CurrentHP = 1000000;
                    caster.MagicDamageMe(blow, false, GameData.DamageType.Magic, foe, 0f, blow);
                    lost += 1000000 - player.CurrentHP;
                    foe.MyStats.CurrentHP = Mathf.Max(1, Mathf.RoundToInt(foe.MyStats.CurrentMaxHP * health));
                }
                player.CurrentHP = own;
                caster.Invulnerable = safe;
                setMask.Invoke(null, new object[] { all });
                return (float)lost;
            }
            int desperate = DungeonTwists.Bit(DungeonTwists.Twist.Desperate);
            while (blow > 1)
            {
                float whole = Hurt(brutal | desperate, .2f, 60);
                blow /= 2;
                if (Hurt(brutal | desperate, .2f, 60) < whole * .65f) break;
            }
            // In turns, so that anything changing over time touches all three alike.
            float plain = 0f, one = 0f, both = 0f;
            for (int round = 0; round < 40; round++) { plain += Hurt(0, .2f); one += Hurt(brutal, .2f); both += Hurt(brutal | desperate, .2f); }
            foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
            log($"  hurt {plain:0}, Brutal x{one / plain:0.00}, with Desperate x{both / plain:0.00}");
            Check(Mathf.Abs(one / plain - DungeonTwists.BrutalDamage) < .08f, "one twist does its part");
            if ((all & desperate) != 0) Check(Mathf.Abs(both / plain - DungeonTwists.BrutalDamage * DungeonTwists.DesperateDamage) < .12f, "two twists multiply");
            Check(DungeonTwists.ChampionChance(.05f) == .1f && Mathf.Abs(DungeonTwists.GearChance(.1f) - .15f) < .001f && Mathf.Abs(DungeonTwists.SignatureChance(.1f) - .2f) < .001f, "every twist's bonus counts");

            float clock = DungeonRuns.Elapsed;
            DungeonRuns.PretendDead = true;
            yield return null;
            yield return null;
            DungeonRuns.PretendDead = false;
            yield return null;
            Check(DungeonRuns.Now.Deaths == 1 && DungeonRuns.Elapsed - clock > DungeonRuns.DeathPenalty - 1f, $"a death costs {DungeonRuns.Elapsed - clock:0} seconds");
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-runs-panel.png"));
            yield return new WaitForSecondsRealtime(.7f);

            var page = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            page.ShowTrialsForTest(true);
            yield return new WaitForSecondsRealtime(1.2f);
            Check(page.FinderTierBlockedForTest(player, -1)?.StartsWith("Finish or give up") == true && !page.ChangeFinderTierForTest(player, -1) && HeroicRewards.ActiveTier == tier, "the finder does not change the difficulty during a run");
            page.ShowTrialsForTest(false);
            int seals = DungeonContracts.SealsAt(tier), levelBefore = player.Level;
            var due = DungeonRuns.Pay(scene, DungeonRuns.Kind.Timed, tier, DungeonRuns.Medal.Gold, DungeonRuns.Count(all));
            limit = Time.realtimeSinceStartup + 60f;
            for (int turn = 0; Time.realtimeSinceStartup < limit && DungeonRuns.Stage == DungeonRuns.Phase.Running; turn++)
            {
                foreach (var npc in Alive().Take(12)) Hit(npc.GetComponent<Character>(), turn);
                yield return null;
            }
            log($"  finished: {DungeonRuns.Stage} in {DungeonRuns.Elapsed:0} s, {DungeonRuns.Waiting} rewards, seals {seals} -> {DungeonContracts.SealsAt(tier)}");
            Check(DungeonRuns.Stage == DungeonRuns.Phase.Over && DungeonClear.CompletedHere(scene), "a full clear finishes the run");
            var record = DungeonRuns.RecordOf(scene, DungeonRuns.Kind.Timed, tier);
            Check(record != null && record.BestTwists == DungeonRuns.Count(all) && record.HardTwists == record.BestTwists && record.BestMedal == DungeonRuns.Medal.Gold, "it is a record");
            int twistCount = DungeonRuns.Count(all), earned = DungeonRuns.Coins;
            var coffer = DungeonRuns.Chest != null ? DungeonRuns.Chest.GetComponent<ClearanceCoffer>() : null;
            Check(coffer != null && coffer.Grade == DungeonRuns.ChestGrade(DungeonRuns.Medal.Gold, twistCount) && !coffer.Opened && Vector3.Distance(coffer.transform.position, caster.transform.position) < 5f, $"a {(coffer != null ? ClearanceCoffer.Names[coffer.Grade] : "no chest")} stands by the player");
            Check(earned > 0 && Enumerable.Range(levelBefore, player.Level - levelBefore + 1).Any(level => earned == DungeonRuns.GoldFor(level, tier, DungeonRuns.Medal.Gold, twistCount, 1f)),
                $"with {earned} gold in it, for level {levelBefore} to {player.Level}");
            Check(DungeonRuns.Returning && DungeonRuns.ReturnIn > 50f && DungeonRuns.Back.Scene == scene, $"and the way back is open ({DungeonRuns.ReturnIn:0} s)");
            bool richer = true;
            foreach (DungeonRuns.Medal medal in new[] { DungeonRuns.Medal.Silver, DungeonRuns.Medal.Gold })
                for (int count = 0; count <= 7; count++) richer &= DungeonRuns.ChestGrade(medal, count) >= DungeonRuns.ChestGrade(medal - 1, count) && (count == 0 || DungeonRuns.ChestGrade(medal, count) >= DungeonRuns.ChestGrade(medal, count - 1));
            Check(richer && DungeonRuns.ChestGrade(DungeonRuns.Medal.Bronze, 0) == 0 && DungeonRuns.ChestGrade(DungeonRuns.Medal.Gold, 4) == ClearanceCoffer.Best, "a better run never gets a poorer chest");
            Check(DungeonContracts.SealsAt(tier) == seals + due.Seals, $"it pays the seals shown (+{due.Seals})");
            var waiting = (List<(Item Item, int Quality)>)AccessTools.Field(typeof(DungeonRuns), "waiting").GetValue(null);
            log("  rewards: " + string.Join(", ", waiting.Select(entry => $"{entry.Item.ItemName} ({entry.Quality})")));
            Check(waiting.Count(entry => !entry.Item.Stackable) == DungeonRuns.Pieces(DungeonRuns.Medal.Gold, DungeonRuns.Count(all)) && waiting.Any(entry => entry.Item.Stackable && entry.Quality == due.Essence), "gear and essence are waiting");
            if (tier > 0) Check(waiting.Where(entry => !entry.Item.Stackable).All(entry => DungeonLoot.IsDungeonGear(entry.Item) && DungeonLoot.ItemTier(entry.Item) == tier), "the gear is of this tier");
            var again = DungeonRuns.Pay(scene, DungeonRuns.Kind.Timed, tier, DungeonRuns.Medal.Gold, DungeonRuns.Count(all));
            Check(again.Seals <= (due.Seals + 1) / 2 + 1 && again.Seals < due.Seals, $"another one today pays about half ({again.Seals})");
            yield return new WaitForSecondsRealtime(1f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-runs-result.png"));
            yield return new WaitForSecondsRealtime(.7f);

            int count2 = waiting.Count;
            string names = string.Join(",", waiting.Select(entry => entry.Item.Id + entry.Quality));
            DungeonRuns.Reload();
            Check(DungeonRuns.Coins == earned && waiting.Count == count2 && string.Join(",", waiting.Select(entry => entry.Item.Id + entry.Quality)) == names, "waiting rewards are saved and loaded");
            record = DungeonRuns.RecordOf(scene, DungeonRuns.Kind.Timed, tier);
            Check(record != null && record.BestTwists == DungeonRuns.Count(all) && DungeonRuns.Pay(scene, DungeonRuns.Kind.Timed, tier, DungeonRuns.Medal.Gold, DungeonRuns.Count(all)).Seals == again.Seals, "so are records and today's runs");

            var bags = GameData.PlayerInv;
            GameData.InCombat = true;
            Check(DungeonRuns.TakeAll() != null && waiting.Count == count2, "nothing is taken in a fight");
            GameData.InCombat = false;
            // Full bags: nothing is lost.
            var held = bags.StoredSlots.Where(slot => slot != null && !slot.TrashSlot).Select(slot => (Slot: slot, slot.MyItem, slot.Quantity)).ToArray();
            var filler = GameData.ItemDB.ItemDB.First(item => item != null && item != bags.Empty && !item.Stackable && item.RequiredSlot == Item.SlotType.Chest);
            foreach (var entry in held) if (entry.MyItem == bags.Empty) entry.Slot.MyItem = filler;
            int gearLeft = waiting.Count(entry => !entry.Item.Stackable), purseGold = bags.Gold;
            string full = DungeonRuns.TakeAll();
            Check(bags.Gold == purseGold + earned && DungeonRuns.Coins == 0 && (coffer == null || coffer.Opened), $"opening it pays the gold once (+{bags.Gold - purseGold})");
            Check(full != null && waiting.Count(entry => !entry.Item.Stackable) == gearLeft, "with full bags the gear waits: " + full);
            foreach (var entry in held.Take(10)) entry.Slot.MyItem = bags.Empty;
            left = DungeonRuns.TakeAll();
            Check(left == null && DungeonRuns.Waiting == 0, "with room everything is taken " + left);

            Check(!finder.TryRun(player, area, DungeonRuns.Kind.Rush, 0, out refused), "not while the clear chest is full: " + refused);
            // The minute is over: not while the clear chest is full, then at once.
            var origin = DungeonRuns.Back.Landing;
            AccessTools.Field(typeof(DungeonRuns), "returnAt").SetValue(null, Time.unscaledTime - 1f);
            yield return new WaitForSecondsRealtime(.4f);
            Check(DungeonRuns.Returning, "the return waits for the clear chest");
            DungeonClear.EmptyChestForTest();
            GameData.InCombat = false;
            float backBy = Time.realtimeSinceStartup + 8f;
            while (Time.realtimeSinceStartup < backBy && DungeonRuns.Returning) { GameData.InCombat = false; yield return null; }
            Check(!DungeonRuns.Returning && Vector3.Distance(caster.transform.position, origin) < 3f, $"then the player is back where the run began ({Vector3.Distance(caster.transform.position, origin):0.0} m)");
            yield return new WaitForSecondsRealtime(.6f);
            }
            // --- A boss rush ------------------------------------------------------------------------------------------------
            foreach (var step in Start(DungeonRuns.Kind.Rush, brutal)) yield return step;
            if (DungeonRuns.Stage != DungeonRuns.Phase.Countdown) yield break;
            limit = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < limit && DungeonRuns.Stage == DungeonRuns.Phase.Countdown) yield return null;
            int total = DungeonRuns.Now.Total, met = 0;
            log($"  {total} bosses: gold {DungeonRuns.Now.Gold:0} s, silver {DungeonRuns.Now.Silver:0} s");
            Check(DungeonRuns.Stage == DungeonRuns.Phase.Running && total >= 2, "the rush has its bosses");
            Character last = null;
            bool reached = true, close = true, single = true, order = true, targeted = true;
            int level = 0;
            limit = Time.realtimeSinceStartup + 25f * Math.Max(1, total);
            while (Time.realtimeSinceStartup < limit && DungeonRuns.Stage == DungeonRuns.Phase.Running)
            {
                var boss = DungeonRuns.RushBoss;
                if (boss != null && boss != last && boss.Alive)
                {
                    last = boss;
                    met++;
                    float far = Vector3.Distance(boss.transform.position, caster.transform.position);
                    close &= far < 45f;
                    order &= boss.MyStats.Level >= level;
                    level = boss.MyStats.Level;
                    yield return new WaitForSecondsRealtime(3f);
                    if (boss == null || !boss.Alive) continue;
                    bool fights = boss.MyNPC.CurrentAggroTarget != null;
                    targeted &= fights;
                    log($"    {DungeonClear.BossName(boss.MyNPC)} level {boss.MyStats.Level} came {far:0} m away; after 3 s {Vector3.Distance(boss.transform.position, caster.transform.position):0} m, fighting {boss.MyNPC.CurrentAggroTarget?.name}");
                    if (met <= 2)
                    {
                        var agent = boss.GetComponent<UnityEngine.AI.NavMeshAgent>();
                        for (int second = 0; second < 8 && boss != null && boss.Alive; second++)
                        {
                            log($"      {second + 3} s: {Vector3.Distance(boss.transform.position, caster.transform.position):0.0} m, agent on {agent?.enabled} mesh {agent?.isOnNavMesh} stopped {(agent != null && agent.isOnNavMesh ? agent.isStopped : false)} speed {agent?.speed:0.0} path {agent?.hasPath} {agent?.pathStatus} to {(agent != null ? Vector3.Distance(agent.destination, caster.transform.position) : 0f):0.0} m from the player, target {boss.MyNPC.CurrentAggroTarget?.name}, melee {AccessTools.Field(typeof(NPC), "inMeleeRange").GetValue(boss.MyNPC)}, casting {boss.GetComponent<CastSpell>()?.isCasting()}, root {boss.MyStats.Rooted} stun {boss.MyStats.Stunned}, run {boss.MyStats.RunSpeed}/{boss.MyStats.actualRunSpeed}");
                            yield return new WaitForSecondsRealtime(1f);
                        }
                        if (boss == null || !boss.Alive) continue;
                        reached &= Vector3.Distance(boss.transform.position, caster.transform.position) < 12f;
                    }
                    if (met == 1) ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-runs-rush.png"));
                    yield return new WaitForSecondsRealtime(.5f);
                    for (int turn = 0; turn < 150 && boss != null && boss.Alive; turn++) { Hit(boss, turn); yield return null; }
                    single &= DungeonRuns.RushBoss == null || DungeonRuns.RushBoss == boss;
                }
                yield return null;
            }
            Check(met == total && DungeonRuns.Stage == DungeonRuns.Phase.Over, $"every boss came and the rush is over ({met} of {total})");
            Check(close, "they come close");
            Check(targeted, "and attack");
            Check(reached, "they walk up to the player");
            Check(single, "one at a time");
            Check(order, "the weakest first");
            Check(DungeonRuns.RecordOf(scene, DungeonRuns.Kind.Rush, tier) != null && DungeonRuns.Waiting > 0, $"it has its own record and reward ({DungeonRuns.Waiting})");
            if (!rushOnly) Check(DungeonRuns.RecordOf(scene, DungeonRuns.Kind.Timed, tier).BestTwists == DungeonRuns.Count(all), "the timed record is untouched");
            for (int i = 0; i < 20 && DungeonRuns.Waiting > 0; i++) { GameData.InCombat = false; left = DungeonRuns.TakeAll(); yield return new WaitForSecondsRealtime(.1f); }
            int kept = DungeonRuns.Waiting;
            log($"  left waiting: {kept} {left}");

            // --- Ends without a reward --------------------------------------------------------------------------------------
            foreach (var step in Start(DungeonRuns.Kind.Timed, 0)) yield return step;
            int purse = DungeonContracts.SealsAt(tier);
            float wait = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < wait && GameData.InCombat) yield return null;
            GameData.InCombat = false;
            bool cleared = DungeonClear.BeginRun();
            log($"  reset {cleared}, {DungeonRuns.Stage}, seals {purse} -> {DungeonContracts.SealsAt(tier)}");
            yield return null;
            yield return null;
            Check(!DungeonRuns.Going && DungeonContracts.SealsAt(tier) == purse && DungeonRuns.Waiting == kept, "resetting the area ends a run without a reward");
            Check(DungeonTwists.Mask == DungeonTwists.Bit(DungeonTwists.Active), "and the day's twist is back");
            plugin.ShowRunsForTest(area, DungeonRuns.Kind.Rush, 0);
            yield return new WaitForSecondsRealtime(1.2f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-runs-records.png"));
            yield return new WaitForSecondsRealtime(.7f);
            plugin.ShowFinderForTest(null);

            // --- The five chests, closed and open ---------------------------------------------------------------------------
            var stage = new GameObject("Chest gallery");
            stage.transform.position = caster.transform.position + 300f * Vector3.up;
            var chests = new List<ClearanceCoffer>();
            for (int grade = 0; grade <= ClearanceCoffer.Best; grade++)
            {
                var one = new GameObject("Gallery chest");
                one.transform.SetParent(stage.transform, false);
                one.transform.localPosition = new Vector3((grade - 2) * 3.1f, 0, 0);
                one.transform.localRotation = Quaternion.Euler(0, 180f, 0);
                ClearanceCoffer.Attach(one, grade);
                chests.Add(one.GetComponent<ClearanceCoffer>());
            }
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.SetParent(stage.transform, false);
            floor.transform.localPosition = new Vector3(0, -.5f, 0);
            floor.transform.localScale = new Vector3(40f, 1f, 40f);
            floor.GetComponent<Renderer>().material.color = new Color(.25f, .24f, .23f);
            var lens = new GameObject("Gallery camera").AddComponent<Camera>();
            lens.transform.SetParent(stage.transform, false);
            lens.transform.localPosition = new Vector3(0, 4.3f, -9.2f);
            lens.transform.localRotation = Quaternion.Euler(22f, 0, 0);
            lens.fieldOfView = 58f;
            lens.depth = 100;
            yield return new WaitForSecondsRealtime(1.6f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-chests-closed.png"));
            yield return new WaitForSecondsRealtime(.5f);
            foreach (var one in chests) one.Open();
            yield return new WaitForSecondsRealtime(1f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-chests-open.png"));
            yield return new WaitForSecondsRealtime(.5f);
            Check(chests.Zip(chests.Skip(1), (a, b) => b.transform.localScale.x > a.transform.localScale.x && b.GetComponentsInChildren<MeshFilter>().Sum(part => part.sharedMesh.vertexCount) > a.GetComponentsInChildren<MeshFilter>().Sum(part => part.sharedMesh.vertexCount)).All(more => more), "each chest is larger and holds more than the last");
            UnityEngine.Object.Destroy(stage);

            // --- And back to another zone -----------------------------------------------------------------------------------
            var port = TravelZones.Find("Azure");
            if (rushOnly && port != null)
            {
                DungeonRuns.Back = new DungeonFinder.Place { Scene = port.Scene, Landing = port.Entrance, Sun = port.Sun, Heading = port.Heading };
                GameData.InCombat = false;
                caster.Alive = true;
                DungeonRuns.GoBack();
                float until = Time.realtimeSinceStartup + 40f;
                while (Time.realtimeSinceStartup < until && (GameData.Zoning || UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != port.Scene)) yield return null;
                Check(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == port.Scene && DungeonRuns.Back == null, "a run begun in another zone ends there");
            }
        }
    }
}
