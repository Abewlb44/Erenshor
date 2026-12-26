using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Law = AscendantRealms.TierWorlds.Law;

namespace AscendantRealms
{
    // worlds=1 in the live test, in a dungeon on a Heroic Tier: the law of every world on real enemies, the moves of the bosses
    // on every tier, the deed and the panel.
    internal static class TierWorldTest
    {
        private static bool allowed;
        // Only what the test or a law does hurts the character.
        private static bool OnlyMeasured(Character __instance, Character __3, ref int __result)
        {
            if (allowed || __instance != GameData.PlayerStats?.Myself || __3 == __instance) return true;
            __result = 0;
            return false;
        }

        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Harmony harmony, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            DungeonTwists.Force(DungeonTwists.Twist.None);
            BossBoons.HoldForTest();
            BossBoons.ExactForTest = true;
            var me = player.Myself;
            foreach (string name in new[] { nameof(Character.DamageMe), nameof(Character.MagicDamageMe) })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), name), prefix: new HarmonyMethod(typeof(TierWorldTest), nameof(OnlyMeasured)) { priority = Priority.First + 1 });
            me.Invulnerable = false;

            // --- Which world, and how bosses differ --------------------------------------------------------------------------------
            var laws = Enumerable.Range(0, 11).Select(at => TierWorlds.LawsFor(scene, at, 100)).ToArray();
            int Count(Law law) => TierWorlds.All.Count(world => (law & world.Law) != 0);
            Check(laws[0] == Law.None && Enumerable.Range(1, 9).All(at => Count(laws[at]) == 1) && laws.Skip(1).Take(9).Distinct().Count() == 9, "Tiers 1 to 9 each have a law of their own, Normal has none");
            Check(Enumerable.Range(0, 200).All(day => Count(TierWorlds.LawsFor(scene, 10, day)) == 2) && Enumerable.Range(0, 200).Select(day => TierWorlds.LawsFor(scene, 10, day)).Distinct().Count() > 12, "Tier 10 joins two, others by the day");
            var bosses = DungeonLoot.ContractBosses().Select(one => one.Boss).Distinct().ToArray();
            var same = bosses.SelectMany(boss => Enumerable.Range(1, 10).Select(at => (boss, at, a: TierBossMechanics.KitAt(boss, at - 1), b: TierBossMechanics.KitAt(boss, at)))).ToArray();
            int alike = same.Count(one => one.at > 1 && one.a.First.Name == one.b.First.Name);
            foreach (int at in Enumerable.Range(0, 11)) { var kit = TierBossMechanics.KitAt(bosses[0], at); log($"  {bosses[0]} Tier {at}: {kit.First.Name} ({kit.First.Move}), {kit.Second.Name}, {kit.Final.Name}"); }
            Check(alike == 0 && same.All(one => !one.b.First.Channel), $"{bosses.Length} bosses open with another move on the next tier ({alike} do not)");

            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            foreach (int at in new[] { tier, 10 })
            {
                plugin.ShowBossJournalForTest(TravelZones.Find(DungeonClear.IsDungeon(scene) ? scene : "Krakengard"), at);
                yield return new WaitForSecondsRealtime(.6f);
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-world-journal{at}.png"));
                yield return new WaitForSecondsRealtime(.4f);
            }
            plugin.ShowFinderForTest(null);

            // --- Enemies -----------------------------------------------------------------------------------------------------------
            yield return new WaitForSecondsRealtime(3f);
            var active = SceneManager.GetActiveScene();
            var foes = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene == active && DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, scene)).Select(npc => npc.GetComponent<Character>())
                .Where(one => one != null && one.Alive && one.MyStats != null && !one.Invulnerable && one.Master == null && one.MyStats.CurrentHP > 0 && !Champions.IsChampion(one) && !bosses.Contains(DungeonClear.BossName(one.MyNPC))).OrderBy(one => Vector3.Distance(one.transform.position, me.transform.position)).ToList();
            var ring = new List<Character>();
            var center = foes[0].transform.position;
            const int Big = 40000000;
            void Move(Character who, Vector3 at)
            {
                if (NavMesh.SamplePosition(at, out var ground, 3f, NavMesh.AllAreas)) at = ground.position;
                var body = who.GetComponent<CharacterController>();
                if (body != null) body.enabled = false;
                var agent = who.GetComponent<NavMeshAgent>();
                if (agent != null && agent.enabled && agent.isOnNavMesh) agent.Warp(at); else who.transform.position = at;
                if (body != null) body.enabled = true;
            }
            bool fighting = true;
            void Hold()
            {
                ring.RemoveAll(one => one == null || !one.Alive);
                foreach (var one in foes) if (ring.Count < 4 && one != null && one.Alive && one.MyStats.CurrentHP > 0 && !ring.Contains(one)) ring.Add(one);
                for (int i = 0; i < ring.Count; i++)
                {
                    var one = ring[i];
                    one.MyNPC.enabled = false;
                    one.MyNPC.CurrentAggroTarget = me;
                    one.MyStats.Level = 12;
                    if (one.MyStats.CurrentMaxHP < 1000000) one.MyStats.CurrentHP = one.MyStats.CurrentMaxHP = Big;
                    var at = center + Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward * 1.5f;
                    if (Vector3.Distance(one.transform.position, at) > 1.5f) Move(one, at);
                }
                GameData.PlayerControl.CurrentTarget = ring[0];
                GameData.InCombat = fighting;
            }
            IEnumerable<object> Wait(float seconds) { float until = Time.time + seconds; while (Time.time < until) { Hold(); yield return null; } }
            int Hit(Character foe)
            {
                int before = foe.MyStats.CurrentHP, lost = 0;
                for (int i = 0; i < 40 && lost == 0; i++) { foe.MagicDamageMe(100000, true, GameData.DamageType.Magic, me, 0f, 100000); lost = before - Math.Max(0, foe.MyStats.CurrentHP); }
                return lost;
            }
            int Once(Character by)
            {
                player.CurrentHP = 50000000;
                allowed = true;
                int before = player.CurrentHP, lost = 0;
                for (int i = 0; i < 40 && lost == 0; i++) { me.MagicDamageMe(100000, false, GameData.DamageType.Magic, by, 0f, 100000); lost = before - player.CurrentHP; }
                allowed = false;
                player.CurrentHP = player.CurrentMaxHP;
                return lost;
            }
            // What the law makes of a hit of 100000. Enemies differ in what theirs become after that.
            int Taken(Character by) { int damage = 100000, own = 100000; TierWorlds.Before(me, by, false, ref damage, ref own); return damage; }
            void Kill(Character foe) { foe.MyStats.CurrentHP = 1; Hit(foe); }
            bool Is(double value, double wanted) => Math.Abs(value - wanted) <= wanted * .04 + 2;
            var struck = new List<(string Name, Character Foe, int Amount)>();
            TierWorlds.Struck = (name, foe, amount) => struck.Add((name, foe, amount));
            IEnumerable<object> Enter(Law law) { fighting = false; TierWorlds.Forced = law; struck.Clear(); foreach (var step in Wait(1.3f)) yield return step; fighting = true; Hold(); }
            Move(me, center);
            TierWorlds.Forced = Law.None; TierWorlds.PausedForTest = false;
            foreach (var step in Wait(1f)) yield return step;
            int plain = Hit(ring[0]), hurt = Taken(ring[0]);
            log($"  a plain hit deals {plain}, one on the player {hurt}");
            int real = Once(ring[0]);
            Check(plain > 0 && hurt == 100000 && real > 0, "steady hits to measure with");

            // --- Souls --------------------------------------------------------------------------------------------------------------
            foreach (var step in Enter(Law.Souls)) yield return step;
            int gathered = 0;
            for (int i = 0; i < TierWorlds.SoulsNeeded; i++)
            {
                Hold(); Kill(ring[0]);
                foreach (var step in Wait(.15f)) yield return step;
                gathered++;
            }
            foreach (var step in Wait(.3f)) yield return step;
            log("  " + TierWorlds.Status(Law.Souls));
            Check(Is(Hit(ring[0]), plain * TierWorlds.SoulDamage) && TierWorlds.DeedDone == 3, $"{gathered} souls: x{Hit(ring[0]) / (float)plain:0.00} damage, deed {TierWorlds.DeedDone}");
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-world-souls.png"));
            foreach (var step in Wait(.5f)) yield return step;

            // --- Winter -------------------------------------------------------------------------------------------------------------
            foreach (var step in Enter(Law.Winter)) yield return step;
            float until = Time.time + 9f;
            while (Time.time < until && TierWorlds.Status(Law.Winter) != "Leave the circle!") { Hold(); yield return null; }
            foreach (var step in Wait(1f)) yield return step;
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-world-winter.png"));
            foreach (var step in Wait(.4f)) yield return step;
            Move(me, center + Vector3.forward * 9f);
            float away = Vector3.Distance(me.transform.position, center);
            int health = player.CurrentHP = player.CurrentMaxHP;
            foreach (var step in Wait(1.5f)) yield return step;
            float brittle = Hit(ring[0]) / (float)plain;
            Check(Is(brittle * 100, 125) && TierWorlds.DeedDone == 2 && player.CurrentHP >= health, $"ice: left it ({away:0.0} m), enemies in it take x{brittle:0.00}");
            Move(me, center);

            // --- Storm --------------------------------------------------------------------------------------------------------------
            foreach (var step in Enter(Law.Storm)) yield return step;
            for (int i = 0; i < TierWorlds.StormHits; i++) Hit(ring[0]);
            bool charged = TierWorlds.Status(Law.Storm).StartsWith("Charged");
            Hit(ring[0]);
            bool none = struck.Count == 0;
            Hit(ring[1]);
            Check(charged && none && struck.Count >= 3 && struck.All(one => Is(one.Amount, plain * TierWorlds.StormShare)) && TierWorlds.DeedDone == 3, $"storm: charged {charged}, passed on to {struck.Count} for {struck.FirstOrDefault().Amount}");
            for (int i = 0; i < TierWorlds.StormHits; i++) Hit(ring[0]);
            health = player.CurrentHP = player.CurrentMaxHP;
            foreach (var step in Wait(TierWorlds.StormHold + .5f)) yield return step;
            Check(player.CurrentHP < health, $"storm: held too long costs {(health - player.CurrentHP) / (float)player.CurrentMaxHP:P0}");

            // --- Eclipse ------------------------------------------------------------------------------------------------------------
            foreach (var step in Enter(Law.Eclipse)) yield return step;
            int dark = Taken(ring[0]);
            until = Time.time + 6f;
            while (Time.time < until && !TierWorlds.Status(Law.Eclipse).Contains("light")) { Hold(); yield return null; }
            string where = TierWorlds.Status(Law.Eclipse);
            foreach (var step in Wait(.6f)) yield return step;
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-world-eclipse.png"));
            foreach (var step in Wait(.4f)) yield return step;
            Move(me, TierWorlds.LightForTest ?? center);
            yield return null;
            Hold();
            Check(Is(dark, hurt * TierWorlds.DarkHurt) && TierWorlds.Lit && Is(Taken(ring[0]), hurt) && Is(Hit(ring[0]), plain * TierWorlds.LightDamage), $"eclipse: dark x{dark / (float)hurt:0.00}, then \"{where}\", lit {TierWorlds.Lit}, x{Hit(ring[0]) / (float)plain:0.00} damage");
            Move(me, center);

            // --- The sworn enemy ------------------------------------------------------------------------------------------------------
            foreach (var step in Enter(Law.Sworn)) yield return step;
            until = Time.time + 14f;
            while (Time.time < until && TierWorlds.SwornForTest == null) { Hold(); yield return null; }
            var enemy = TierWorlds.SwornForTest;
            if (enemy != null) enemy.MyStats.Level = 12;
            for (int i = 0; i < 4; i++) { Hold(); Kill(ring[0]); foreach (var step in Wait(.1f)) yield return step; }
            float grown = enemy != null ? Taken(enemy) / (float)hurt : 0f;
            string hunt = TierWorlds.Status(Law.Sworn);
            int gold = GameData.PlayerInv.Gold;
            if (enemy != null) { Move(enemy, center + Vector3.right * 3f); Kill(enemy); }
            foreach (var step in Wait(.2f)) yield return step;
            Check(Is(grown * 100, 120) && GameData.PlayerInv.Gold > gold && Is(Hit(ring[0]), plain * TierWorlds.SwornPower), $"sworn: \"{hunt}\", hits x{grown:0.00}, paid {GameData.PlayerInv.Gold - gold} gold");
            GameData.PlayerInv.Gold = gold;

            // --- Glass --------------------------------------------------------------------------------------------------------------
            foreach (var step in Enter(Law.Glass)) yield return step;
            until = Time.time + 10f;
            while (Time.time < until && !TierWorlds.Status(Law.Glass).Contains("is glass")) { if (Time.frameCount % 30 == 0) { Hold(); Hit(ring[1]); } Hold(); yield return null; }
            struck.Clear();
            Hit(ring[1]);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-world-glass.png"));
            foreach (var step in Wait(TierWorlds.GlassLasts + .4f)) yield return step;
            Check(struck.Count >= 3 && struck.All(one => Is(one.Amount, plain * TierWorlds.GlassShare)), $"glass: left alone it shatters over {struck.Count} for {struck.FirstOrDefault().Amount}");
            until = Time.time + TierWorlds.GlassEvery;
            while (Time.time < until && !TierWorlds.Status(Law.Glass).Contains("is glass")) { Hold(); yield return null; }
            struck.Clear();
            player.CurrentHP = health = player.CurrentMaxHP;
            Hit(ring[0]);
            int cut = health - player.CurrentHP;
            foreach (var step in Wait(TierWorlds.GlassLasts + .4f)) yield return step;
            Check(Is(cut, player.CurrentMaxHP * TierWorlds.GlassReturn) && struck.Count == 0, $"glass: hitting it costs {cut} of {player.CurrentMaxHP}, and it does not shatter");

            // --- Time --------------------------------------------------------------------------------------------------------------
            foreach (var step in Enter(Law.Time)) yield return step;
            int now = Once(ring[0]), later = TierWorlds.Owed;
            Kill(ring[0]);
            foreach (var step in Wait(.2f)) yield return step;
            bool undone = TierWorlds.Owed == 0;
            Hold();
            Once(ring[0]);
            player.CurrentHP = player.CurrentMaxHP;
            foreach (var step in Wait(TierWorlds.TimeDelay + .3f)) yield return step;
            Check(now > 0 && Is(Taken(ring[0]), hurt * TierWorlds.TimeNow) && Is(later, now * TierWorlds.TimeOwed / TierWorlds.TimeNow) && undone && player.CurrentHP > 0 && player.CurrentHP < player.CurrentMaxHP * .2f,
                $"time: {now} now, {later} later, a kill undoes it {undone}; left alone it leaves {player.CurrentHP} of {player.CurrentMaxHP}");
            player.CurrentHP = player.CurrentMaxHP;

            // --- Fire --------------------------------------------------------------------------------------------------------------
            foreach (var step in Enter(Law.Fire)) yield return step;
            for (int i = 0; i < 10; i++) Hit(ring[0]);
            float hot = Hit(ring[0]) / (float)plain;
            for (int i = 0; i < 9; i++) Hit(ring[0]);
            Check(Is(hot * 100, 115) && struck.Count >= 3 && TierWorlds.DeedDone == 4, $"fire: x{hot:0.00} at half heat, the eruption hits {struck.Count} for {struck.FirstOrDefault().Amount}");

            // --- The moon ------------------------------------------------------------------------------------------------------------
            foreach (var step in Enter(Law.Moon)) yield return step;
            float calm = Taken(ring[0]) / (float)hurt;
            TierWorlds.AgeForTest(62f);
            yield return null; yield return null;
            Hold();
            float red = Taken(ring[0]) / (float)hurt;
            gold = GameData.PlayerInv.Gold;
            Kill(ring[0]);
            foreach (var step in Wait(.2f)) yield return step;
            int found = GameData.PlayerInv.Gold - gold;
            foreach (var step in Wait(.8f)) yield return step;
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-world-moon.png"));
            foreach (var step in Wait(.4f)) yield return step;
            Check(Is(calm * 100, 100) && Is(red * 100, 120) && found > 0, $"moon: x{calm:0.00} before, x{red:0.00} under it, a kill pays {found} gold");

            // --- The deed ------------------------------------------------------------------------------------------------------------
            int seals = DungeonContracts.SealsAt(tier);
            TierWorlds.ForgetPaidForTest();
            for (int i = 0; i < 14; i++) { Hold(); Kill(ring[0]); foreach (var step in Wait(.1f)) yield return step; }
            int got = DungeonContracts.SealsAt(tier) - seals;
            Check(TierWorlds.Paid && got == TierWorlds.DeedSeals(tier), $"the deed pays {got} seals, once");
            TierWorlds.ReloadForTest();
            yield return null; yield return null;
            Check(TierWorlds.Paid, "and it is saved with the character");
            DungeonContracts.AddSeals(-got, tier);
            TierWorlds.ForgetPaidForTest();
            GameData.PlayerInv.Gold = gold;

            // --- The light of every world -----------------------------------------------------------------------------------------------
            TierWorlds.PausedForTest = true;
            yield return null; yield return null;
            var own = RenderSettings.ambientLight;
            TierWorlds.PausedForTest = false;
            yield return null; yield return null;
            yield return new WaitForEndOfFrame();
            Check(RenderSettings.ambientLight != own, $"the world colours the light: {own} becomes {RenderSettings.ambientLight}");
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-world-light.png"));
            yield return new WaitForSecondsRealtime(.4f);
            TierWorlds.PausedForTest = true;
            yield return null; yield return null;
            Check(RenderSettings.ambientLight == own, "and the area's own light comes back");
            TierWorlds.Struck = null; TierWorlds.Forced = null; BossBoons.ExactForTest = false;
        }
    }
}
