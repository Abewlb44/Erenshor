using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    // openworld=packs, windups, camp or nemesis in the live test, in an outdoor zone; combos=1 anywhere with enemies.
    internal static class OpenWorldTest
    {
        private static WaitForSecondsRealtime Wait(float seconds) => new WaitForSecondsRealtime(seconds);
        private static float Now => Time.realtimeSinceStartup;
        private static void Mend(Stats player) { player.CurrentHP = player.CurrentMaxHP; player.CurrentMana = player.GetCurrentMaxMana(); }
        private static void Shot(string home, string name) => ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-open-{name}.png"));

        private static bool Stand(Character caster, Vector3 near, Vector3? look = null)
        {
            if (!NavMesh.SamplePosition(near, out var spot, 8f, NavMesh.AllAreas)) return false;
            caster.transform.position = spot.position + .2f * Vector3.up;
            if (look is Vector3 at) caster.transform.LookAt(new Vector3(at.x, caster.transform.position.y, at.z));
            Physics.SyncTransforms();
            return true;
        }

        private static IEnumerable<object> Kill(Character foe, Character by)
        {
            for (int i = 0; i < 120 && foe != null && foe.Alive; i++)
            {
                int amount = foe.MyStats.CurrentMaxHP * 10;
                if (i % 3 == 0) foe.MagicDamageMe(amount, true, GameData.DamageType.Magic, by, 0f, 0);
                else if (i % 3 == 1) foe.DamageMe(amount, true, GameData.DamageType.Physical, by, false, false, 0);
                else foe.MagicDamageMe(amount, true, GameData.DamageType.Poison, by, 0f, 0);
                yield return null;
            }
        }

        private static void Calm() { foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>()) if (!npc.SimPlayer) { npc.AggroTable?.Clear(); npc.CurrentAggroTarget = null; } }
        private static Character[] Ordinary(string scene, Stats player) => ZoneEvents.Recruits(scene, player, true).Select(npc => npc.GetComponent<Character>()).ToArray();

        internal static IEnumerable<object> Steps(string which, string scene, int tier, Stats player, string home, Harmony harmony, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            EnemyCamps.Paused = which != "camp"; Nemesis.Paused = true; WindUps.Paused = true;
            BossBoons.HoldForTest();
            // Enemies leave someone alone who cannot be hurt.
            player.Myself.Invulnerable = which is "camp" or "nemesis";
            if (which == "danger") return DangerTest.Steps(scene, tier, player, home, log, Check);
            return which == "packs" ? Packs(scene, tier, player, home, log, Check) : which == "windups" ? Swings(scene, tier, player, home, log, Check)
                : which == "hits" ? Hits(scene, tier, player, log, Check) : which == "patrols" ? PatrolTest.Steps(scene, tier, player, home, log, Check) : which == "camp" ? Camp(scene, tier, player, home, log, Check) : Feud(scene, tier, player, home, log, Check);
        }

        // --- Packs --------------------------------------------------------------------------------------------------------------

        private static IEnumerable<object> Packs(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            var me = player.Myself;
            yield return Wait(4f);
            Check(TierLayout.Packs == (tier == 0), $"packs only on Normal ({TierLayout.Packs}, tier {tier})");
            if (tier > 0) yield break;
            var packs = TierLayout.Squads.Where(squad => !squad.Patrol).ToArray();
            int inPacks = packs.Sum(pack => pack.Slots.Count), all = UnityEngine.Object.FindObjectsOfType<NPC>().Count(DungeonClear.Combatant);
            log($"{TierLayout.Report}; {packs.Length} packs, {inPacks} enemies of about {all}");
            Check(packs.Length >= 3 && inPacks < all * (DungeonClear.IsDungeon(scene) ? .65f : .5f), "some enemies stand in packs, most do not");
            Check(packs.All(pack => pack.Slots.Count >= 2 && pack.Slots.Count <= 3), "packs of two or three");
            Check(packs.All(pack => pack.Slots.Count(slot => slot.Role != TierSquads.Role.None) == 1), "one of each pack has a job");
            Check(new[] { TierSquads.Role.Mender, TierSquads.Role.Shieldbearer, TierSquads.Role.Caller }.All(role => packs.Any(pack => pack.Slots.Any(slot => slot.Role == role))), "healers, guards and callers");
            Check(!TierWorlds.Here && TierLayout.ChampionFactor == 1f, "no host and no tier on Normal");
            Character[] Members(TierLayout.Squad pack) => pack.Slots.Select(slot => UnityEngine.Object.FindObjectsOfType<Character>().FirstOrDefault(one => one.Alive && TierSquads.RoleOf(one) == slot.Role && TierSquads.SquadOf(one).Any() && slot.Squad == pack
                && pack.Slots.Any(other => other == slot) && Vector3.Distance(one.transform.position, slot.Home) < 45f)).Where(one => one != null).Distinct().ToArray();
            var callers = UnityEngine.Object.FindObjectsOfType<Character>().Where(one => one.Alive && TierSquads.RoleOf(one) == TierSquads.Role.Caller).ToArray();
            bool ran = false, brought = false, stopped = false;
            foreach (var caller in callers)
            {
                if (caller == null || !caller.Alive) continue;
                if (!Stand(me, caller.transform.position + 5f * Vector3.back, caller.transform.position)) continue;
                yield return Wait(.5f);
                caller.MyNPC.ForceAggroOn(me);
                yield return Wait(.6f);
                TierSquads.HurryForTest(caller);
                float until = Now + 3f;
                while (Now < until && !TierSquads.Busy(caller)) { Mend(player); yield return null; }
                if (!TierSquads.Busy(caller)) { Calm(); continue; }
                var from = caller.transform.position;
                if (ran && brought && !stopped)
                {
                    yield return Wait(.6f);
                    for (float hold = Now + .8f; Now < hold;) { caller.MyStats.Stunned = true; Mend(player); yield return null; }
                    stopped = !TierSquads.Busy(caller);
                    log($"  stunned on the way: still running {TierSquads.Busy(caller)}");
                    break;
                }
                var others = UnityEngine.Object.FindObjectsOfType<Character>().Where(one => TierSquads.RoleOf(one) != TierSquads.Role.None && !TierSquads.SquadOf(caller).Contains(one) && one.MyNPC?.CurrentAggroTarget == null).ToArray();
                float far = 0f, start = Now;
                bool shot = false;
                while (TierSquads.Busy(caller) && Now - start < 16f)
                {
                    Mend(player);
                    far = Mathf.Max(far, Vector3.Distance(from, caller.transform.position));
                    if (!shot && Now - start > 1.2f) { shot = true; me.transform.LookAt(new Vector3(caller.transform.position.x, me.transform.position.y, caller.transform.position.z)); Shot(home, "caller"); }
                    yield return null;
                }
                yield return Wait(.5f);
                int called = others.Count(one => one != null && one.MyNPC != null && one.MyNPC.CurrentAggroTarget == me);
                log($"  {DungeonClear.BossName(caller.MyNPC)} ran {far:0} m in {Now - start:0.0} s and brought {called}");
                ran |= far > 6f; brought |= called > 0;
                Calm();
                yield return Wait(.5f);
            }
            // The pack of the last one may be all there is: then one that ran is stopped itself.
            if (ran && brought && !stopped)
                foreach (var caller in callers.Where(one => one != null && one.Alive))
                {
                    Calm();
                    yield return Wait(1f);
                    Stand(me, caller.transform.position + 5f * Vector3.back, caller.transform.position);
                    caller.MyNPC.ForceAggroOn(me);
                    yield return Wait(.6f);
                    TierSquads.HurryForTest(caller);
                    for (float until = Now + 3f; Now < until && !TierSquads.Busy(caller);) { Mend(player); yield return null; }
                    if (!TierSquads.Busy(caller)) continue;
                    for (float hold = Now + .8f; Now < hold;) { caller.MyStats.Stunned = true; Mend(player); yield return null; }
                    stopped = !TierSquads.Busy(caller);
                    log($"  stunned on the way, second try: still running {TierSquads.Busy(caller)}");
                    break;
                }
            Check(ran, "a caller runs");
            Check(brought, "and brings another pack");
            Check(stopped, "a stunned caller stops running");
            var guard = UnityEngine.Object.FindObjectsOfType<Character>().Where(one => one.Alive && TierSquads.RoleOf(one) == TierSquads.Role.Shieldbearer)
                .Select(one => (Guard: one, Friend: TierSquads.SquadOf(one).FirstOrDefault(other => other != null && other.Alive && other != one))).FirstOrDefault(pair => pair.Friend != null);
            Check(guard.Guard != null, "a guard with a friend");
            if (guard.Guard != null)
            {
                Stand(me, guard.Guard.transform.position + 6f * Vector3.back, guard.Guard.transform.position);
                guard.Friend.GetComponent<NavMeshAgent>()?.Warp(guard.Guard.transform.position + 2f * Vector3.right);
                guard.Guard.MyNPC.ForceAggroOn(me); guard.Friend.MyNPC.ForceAggroOn(me);
                yield return Wait(1f);
                int damage = 1000, basis = 1000;
                TierSquads.Before(guard.Friend, me, false, ref damage, ref basis);
                Check(Mathf.Abs(damage - 600) <= 2, $"a guard takes 40% off for its friends ({damage} of 1000)");
                Shot(home, "guard");
                yield return Wait(.4f);
            }
        }

        // --- Wind-ups -----------------------------------------------------------------------------------------------------------

        private static IEnumerable<object> Swings(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            var me = player.Myself;
            var foes = Ordinary(scene, player);
            Check(foes.Length > 0, "an enemy to promote");
            if (foes.Length == 0) yield break;
            var foe = foes[0];
            Champions.Promote(foe, Champions.Trait.Frenzied);
            var place = foe.transform.position;
            Stand(me, place + 4f * Vector3.back, place);
            foe.MyNPC.AggroOn(me);
            WindUps.Paused = false;
            float began = Now;
            while (!WindUps.Busy && Now - began < 14f) { Mend(player); foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP; if (foe.MyNPC.CurrentAggroTarget == null) foe.MyNPC.AggroOn(me); yield return null; }
            Check(WindUps.Busy && Now - began > 4f, $"a champion winds up by itself after {Now - began:0.0} s");
            WindUps.Paused = true;
            yield return Wait(1f);
            Shot(home, "windup");

            // Ignored: the player stays inside. Whatever else hits in that moment is not counted.
            WindUps.ForgetForTest();
            for (int turn = 0; turn < 4; turn++)
            {
                Stand(me, foe.transform.position + 2f * Vector3.back, foe.transform.position);
                foe.MyNPC.ForceAggroOn(me);
                WindUps.Begin(foe, me);
                var stood = foe.transform.position;
                int low = player.CurrentMaxHP;
                string how = new[] { "hit", "dodge", "stun", "burst" }[turn];
                for (float end = Now + 4f; WindUps.Busy && Now < end;)
                {
                    foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
                    if (how == "dodge") Stand(me, WindUps.Place.At + 14f * Vector3.back, foe.transform.position);
                    else if (how == "stun") foe.MyStats.Stunned = true;
                    else if (how == "burst") foe.MyStats.CurrentHP = (int)(foe.MyStats.CurrentMaxHP * .7f);
                    else me.transform.position = new Vector3(WindUps.Place.At.x, me.transform.position.y, WindUps.Place.At.z);
                    player.CurrentHP = player.CurrentMaxHP;
                    yield return null;
                    low = Math.Min(low, player.CurrentHP);
                }
                float share = 100f * (player.CurrentMaxHP - low) / player.CurrentMaxHP;
                log($"  {how}: {WindUps.Last}, health down to {100f - share:0}%, moved {Vector3.Distance(stood, foe.transform.position):0.0} m, stronger hits {WindUps.HitsLeft}");
                var wanted = how == "hit" ? WindUps.End.Hit : how == "dodge" ? WindUps.End.Dodged : WindUps.End.Interrupted;
                Check(WindUps.Last == wanted, $"{how}: {wanted}");
                if (how == "hit") Check(share >= 5f && share <= WindUps.Pain(tier) + 12f && player.Myself.Alive && WindUps.HitsLeft == 0, $"ignored, it hurts but does not kill ({share:0}% of health, at most {WindUps.Pain(tier)}% its own)");
                else
                {
                    Check(WindUps.HitsLeft == WindUps.OpenHits, $"{how}: three stronger hits");
                    var got = new List<int>();
                    for (int i = 0; i < 4; i++) { int damage = 1000, basis = 1000; WindUps.Before(foe, me, false, ref damage, ref basis); got.Add(damage); }
                    Check(got.SequenceEqual(new[] { 1400, 1400, 1400, 1000 }), $"{how}: +40% three times ({string.Join(", ", got)})");
                }
                yield return Wait(.5f);
            }
            WindUps.Begin(foe, me);
            var skill = GameData.SkillDatabase.SkillDatabase.First(one => one != null && one.SkillName == "Kick");
            WindUps.SkillUsed(skill, foe);
            Check(!WindUps.Busy && WindUps.Last == WindUps.End.Interrupted, "Kick interrupts it");
            yield return Wait(1f);
            Check(!foe.MyStats.Rooted, "it walks again afterwards");
            WindUps.Begin(foe, me);
            foreach (var step in Kill(foe, me)) yield return step;
            yield return Wait(.3f);
            Check(!WindUps.Busy, "a dead enemy strikes no more");
        }

        // --- The stronghold -----------------------------------------------------------------------------------------------------

        private static IEnumerable<object> Camp(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            var me = player.Myself;
            var inventory = GameData.PlayerInv;
            EnemyCamps.ClearForTest();
            float began = Now;
            while (EnemyCamps.Now != EnemyCamps.Phase.Guards && Now - began < 60f) yield return null;
            Check(EnemyCamps.Now == EnemyCamps.Phase.Guards, $"a stronghold appears ({Now - began:0} s)");
            if (EnemyCamps.Now != EnemyCamps.Phase.Guards) yield break;
            var site = EnemyCamps.Site;
            var foes = EnemyCamps.Defenders.ToArray();
            log($"  {ZoneEvents.Recruits(scene, player).Count} more could come");
            log($"{Vector3.Distance(site, me.transform.position):0} m away: " + string.Join(", ", foes.Select(foe => $"{DungeonClear.BossName(foe.MyNPC)} {foe.MyStats.Level}")));
            yield return Wait(4f);
            Check(foes.All(foe => foe != null && Vector3.Distance(foe.transform.position, site) < 12f), "its people stand there: " + string.Join(", ", foes.Select(foe => Vector3.Distance(foe.transform.position, site).ToString("0"))));
            EnemyCamps.ReloadForTest();
            Check(Vector3.Distance(EnemyCamps.Site, site) < .1f, "the place is kept");
            int rounds = 0;
            foreach (int rank in new[] { 1, 2 })
            {
                rounds++;
                if (rank == 2)
                {
                    Stand(me, site + 60f * Vector3.back);
                    Calm();
                    EnemyCamps.EndCalmForTest();
                    began = Now;
                    while (EnemyCamps.Now != EnemyCamps.Phase.Guards && Now - began < 50f) { Mend(player); if (GameData.InCombat) Calm(); yield return null; }
                    if (EnemyCamps.Now == EnemyCamps.Phase.None && ZoneEvents.Recruits(scene, player).Count < EnemyCamps.WaveSize + 2) { log("  too few enemies are back to hold it again"); break; }
                    Check(EnemyCamps.Now == EnemyCamps.Phase.Guards, $"after the calm it is held again ({EnemyCamps.Now})");
                    if (EnemyCamps.Now != EnemyCamps.Phase.Guards) yield break;
                }
                Check(EnemyCamps.Rank == rank, $"captain of rank {rank}");
                Stand(me, site + 11f * Vector3.back, site);
                for (float t = Now + 1.5f; Now < t;) { Mend(player); yield return null; }
                if (rank == 1) Shot(home, "camp");
                yield return Wait(.4f);
                foreach (var foe in EnemyCamps.Defenders.ToArray()) { Mend(player); foreach (var step in Kill(foe, me)) yield return step; }
                yield return Wait(1f);
                // Where few enemies are left the captain comes at once.
                bool few = EnemyCamps.Now == EnemyCamps.Phase.Captain;
                if (few) log("  too few enemies for a second wave");
                else Check(EnemyCamps.Now == EnemyCamps.Phase.Second && EnemyCamps.Defenders.Any() && EnemyCamps.Quiet, $"the second wave comes ({EnemyCamps.Now}, {EnemyCamps.Defenders.Count()})");
                if (!few) foreach (var foe in EnemyCamps.Defenders.ToArray()) { Mend(player); foreach (var step in Kill(foe, me)) yield return step; }
                yield return Wait(1.2f);
                var captain = EnemyCamps.Captain;
                if (captain == null) log($"  no captain: {ZoneEvents.Recruits(scene, player).Count} could come, {EnemyCamps.Defenders.Count()} of the wave alive, {Vector3.Distance(me.transform.position, site):0} m from the site, {(me.Alive ? "alive" : "dead")}");
                Check(captain != null && (Champions.TraitsOf(captain) & Champions.Trait.Captain) != 0, $"then a captain ({EnemyCamps.Now})");
                if (captain == null) yield break;
                yield return Wait(1f);
                log($"  {Champions.Rank(Champions.TraitsOf(captain))}, level {captain.MyStats.Level}, {captain.MyStats.CurrentMaxHP:N0} health; with {EnemyCamps.Defenders.Count() - 1} guards");
                me.transform.LookAt(new Vector3(captain.transform.position.x, me.transform.position.y, captain.transform.position.z));
                if (rank == 1) Shot(home, "captain");
                yield return Wait(.4f);
                int gold = inventory.Gold, seals = DungeonContracts.Seals;
                foreach (var foe in EnemyCamps.Defenders.OrderBy(one => one == captain ? 1 : 0).ToArray()) { Mend(player); foreach (var step in Kill(foe, me)) yield return step; }
                yield return Wait(1f);
                Check(EnemyCamps.Now == EnemyCamps.Phase.Chest && EnemyCamps.Chest != null, $"a chest stands there ({EnemyCamps.Now})");
                Check(inventory.Gold > gold && DungeonContracts.Seals - seals == 2 + rank / 2, $"gold +{inventory.Gold - gold}, seals +{DungeonContracts.Seals - seals}");
                Stand(me, site + 7f * Vector3.back, site);
                yield return Wait(1f);
                if (rank == 1) Shot(home, "chest");
                yield return Wait(.4f);
                int Things() => inventory.StoredSlots.Count(slot => slot != null && slot.MyItem != null && slot.MyItem != inventory.Empty);
                int before = Things();
                Stand(me, site + 1.5f * Vector3.back, site);
                yield return Wait(1.2f);
                if (EnemyCamps.Now == EnemyCamps.Phase.Chest)
                {
                    var held = inventory.StoredSlots.Where(slot => slot != null && slot.MyItem != null && slot.MyItem != inventory.Empty).ToArray();
                    Check(EnemyCamps.Chest != null, "full bags: the chest waits");
                    log("  full bags, some room is made");
                    foreach (var slot in held.Where(slot => slot.MyItem.RequiredSlot == Item.SlotType.General).Take(12)) { slot.MyItem = inventory.Empty; slot.Quantity = 1; }
                    before = Things();
                    yield return Wait(1.5f);
                }
                log($"  things in the bags {before} -> {Things()}");
                Check(EnemyCamps.Now == EnemyCamps.Phase.Calm && Things() > before, $"the chest pays, then it is calm ({EnemyCamps.Now}, {(me.Alive ? "alive" : "dead")}, {(EnemyCamps.Chest == null ? 0f : Vector3.Distance(me.transform.position, EnemyCamps.Chest.transform.position)):0.0} m)");
                yield return Wait(3.5f);
                Check(EnemyCamps.DulledForTest > 0 && EnemyCamps.Quiet, $"enemies notice less ({EnemyCamps.DulledForTest})");
            }
            Check(Enumerable.Range(1, 4).All(rank => EnemyCamps.HealthOf(rank + 1) > EnemyCamps.HealthOf(rank)) && EnemyCamps.PowerOf(EnemyCamps.BestCaptain) <= 1.21f, "captains grow within limits");
            EnemyCamps.Reborn();
            Check(EnemyCamps.Rank == 1 && EnemyCamps.DulledForTest == 0, "a rebirth starts over");
        }

        // openworld=hits: how hard and how often it hits, next to the zone's ordinary enemies.
        private static IEnumerable<object> Hits(string scene, int tier, Stats player, Action<string> log, Action<bool, string> Check)
        {
            var me = player.Myself;
            Nemesis.ClearForTest();
            var start0 = me.transform.position;
            var result = new List<(string Name, int Level, float Hit, float Second)>();
            IEnumerable<object> Measure(Character foe, string name, float seconds)
            {
                Stand(me, foe.transform.position + 2f * Vector3.back, foe.transform.position);
                foe.MyNPC.AggroOn(me);
                for (float t = Now + 1f; Now < t;) { Mend(player); yield return null; }
                Nemesis.LostForTest = Nemesis.HitsForTest = 0;
                float start = Now;
                while (Now - start < seconds && foe != null && foe.Alive && me.Alive)
                {
                    foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
                    if (foe.MyNPC.CurrentAggroTarget == null) foe.MyNPC.AggroOn(me);
                    Mend(player);
                    yield return null;
                }
                double sum = Nemesis.LostForTest; int hits = Nemesis.HitsForTest;
                if (!me.Alive) log("  you died");
                result.Add((name, foe.MyStats.Level, hits == 0 ? 0f : (float)(sum / hits), (float)(sum / seconds)));
                log($"  {name}, level {foe.MyStats.Level}, {foe.MyStats.CurrentMaxHP:N0} health: {hits} hits of {(hits == 0 ? 0 : sum / hits):0}, {sum / seconds:0} a second ({100 * sum / seconds / player.CurrentMaxHP:0.0}% of your {player.CurrentMaxHP:N0} health)");
                Calm();
            }
            var foes = Ordinary(scene, player).OrderBy(one => Math.Abs(one.MyStats.Level - player.Level)).GroupBy(one => DungeonClear.BossName(one.MyNPC)).Select(group => group.First()).Take(4).ToArray();
            foreach (var foe in foes) foreach (var step in Measure(foe, DungeonClear.BossName(foe.MyNPC), 8f)) yield return step;
            int ordinary = result.Count;
            Nemesis.Paused = false;
            foreach (int beaten in new[] { 1, 5 })
                foreach (var kind in foes.Take(2))
                {
                    Nemesis.ClearForTest();
                    Stand(me, start0);
                    Nemesis.HitForTest(kind); Nemesis.DieForTest(); Nemesis.SetForTest(beaten); Nemesis.Wait = .2f;
                    float began = Now;
                    while (Nemesis.Body == null && Now - began < 25f) { Mend(player); if (GameData.InCombat) Calm(); yield return null; }
                    if (Nemesis.Body == null) { log("  did not appear"); continue; }
                    yield return Wait(.5f);
                    foreach (var step in Measure(Nemesis.Body, $"{Nemesis.Full} x{beaten}", 8f)) yield return step;
                }
            Nemesis.ClearForTest();
            // At the level of the player, by the game's own growth with level.
            float usual = result.Take(ordinary).Where(one => one.Second > 0f).Select(one => one.Second * LevelSync.DamageAt(player.Level) / LevelSync.DamageAt(one.Level)).DefaultIfEmpty(0f).Average();
            foreach (var one in result.Skip(ordinary)) log($"  {one.Name}: x{(usual > 0f ? one.Second / usual : 0f):0.00} of an ordinary enemy of your level ({usual:0} a second)");
            Check(usual > 0f && result.Skip(ordinary).Any() && result.Skip(ordinary).All(one => one.Second <= usual * 2.2f), "it never hits much harder than its kind");
        }

        // --- The nemesis --------------------------------------------------------------------------------------------------------

        private static IEnumerable<object> Feud(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            var me = player.Myself;
            var inventory = GameData.PlayerInv;
            var home0 = me.transform.position;
            Nemesis.ClearForTest();
            Check(!Nemesis.Known, "no nemesis at first");
            var kinds = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, scene) && npc.GetComponent<Character>()?.MyNPC != null).GroupBy(npc => npc.NPCName).Select(group => group.First()).ToArray();
            int known = 0;
            foreach (var npc in kinds)
            {
                bool took = Nemesis.Remember(npc.GetComponent<Character>(), player, scene);
                string body = Nemesis.PrefabForTest;
                bool same = took && TierLayout.Load(body)?.GetComponent<NPC>().NPCName == npc.NPCName;
                if (same) known++;
                log($"  {npc.NPCName}: {(took ? $"{body}{(same ? "" : " (another body)")}" : "not a nemesis")}");
                Nemesis.ClearForTest();
            }
            Check(known * 2 >= kinds.Length, $"most come back in their own body ({known} of {kinds.Length})");

            float last = 0f, most = 0f;
            for (int beaten = 1; beaten <= 10; beaten++) { float health = Nemesis.HealthOf(beaten); log($"  beaten you {beaten}: health x{health:0.0}, damage x{Nemesis.DamageOf(beaten):0.00}, loot {Nemesis.SpoilsOf(beaten)}"); if (beaten == 5) most = health; last = health; }
            Check(Mathf.Abs(most - 3.6f) < .01f && last < most * .6f && Nemesis.DamageOf(50) <= 1.26f && Nemesis.HealthOf(50) >= 1.7f && Nemesis.SpoilsOf(8) > Nemesis.SpoilsOf(5), "it stops growing after five victories, then weakens; its loot goes on");

            // A real death.
            var killer = Ordinary(scene, player).FirstOrDefault();
            Check(killer != null, "a killer");
            if (killer == null) yield break;
            string name = DungeonClear.BossName(killer.MyNPC);
            Nemesis.HitForTest(killer);
            Nemesis.DieForTest();
            Check(Nemesis.Known && Nemesis.Beaten == 1 && Nemesis.Full.StartsWith(name, StringComparison.Ordinal), $"your killer is remembered: {Nemesis.Full}");
            Nemesis.ReloadForTest();
            Check(Nemesis.Known && Nemesis.Beaten == 1, "and kept");
            Nemesis.Paused = false;
            Nemesis.Wait = .5f;
            yield return Wait(4f);
            Check(Nemesis.Body == null, "not in the zone where it happened, so soon");

            foreach (int beaten in new[] { 1, 5 })
            {
                if (!Nemesis.Known) { Nemesis.HitForTest(killer != null && killer.Alive ? killer : Ordinary(scene, player).First()); Nemesis.DieForTest(); }
                Nemesis.SetForTest(beaten);
                Stand(me, home0);
                Nemesis.Wait = .5f;
                float began = Now;
                while (Nemesis.Body == null && Now - began < 40f) { Mend(player); if (GameData.InCombat) Calm(); yield return null; }
                var foe = Nemesis.Body;
                Check(foe != null, $"it appears ({Now - began:0} s{(foe == null ? "; " + Nemesis.HeldForTest : "")})");
                if (foe == null) yield break;
                yield return Wait(1f);
                var alike = Ordinary(scene, player).Where(one => Math.Abs(one.MyStats.Level - player.Level) <= 2).Select(one => one.MyStats.CurrentMaxHP).OrderBy(one => one).ToArray();
                float ordinary = alike.Length >= 3 ? alike[alike.Length / 2] : tier == 0 ? LevelSync.HealthAt(player.Level) * OpenWorldHealth.More : 0f;
                log($"  {Nemesis.Full}, {Vector3.Distance(foe.transform.position, me.transform.position):0} m away, level {foe.MyStats.Level}, {foe.MyStats.CurrentMaxHP:N0} health (ordinary {ordinary:N0}), {Champions.Rank(Champions.TraitsOf(foe))}, target {foe.MyNPC.CurrentAggroTarget?.name ?? "nobody"}");
                Check(Math.Abs(foe.MyStats.Level - player.Level) <= 1, "of your level");
                Check(ordinary == 0f || foe.MyStats.CurrentMaxHP < ordinary * 5.5f && foe.MyStats.CurrentMaxHP > ordinary * 1.4f, $"health within limits (x{foe.MyStats.CurrentMaxHP / ordinary:0.0})");
                Check(foe.MyNPC.CurrentAggroTarget == null, "it waits for you");
                Stand(me, foe.transform.position + 7f * Vector3.back, foe.transform.position);
                if (tier == 0) me.Invulnerable = false;
                foe.MyNPC.AggroOn(me);
                // Whatever hits this character, it lives. On a Heroic Tier one blow may be too much for it.
                for (float t = Now + 2f; Now < t;) { Mend(player); if (foe.MyNPC.CurrentAggroTarget == null) foe.MyNPC.AggroOn(me); yield return null; }
                if (tier == 0) Check(foe.MyNPC.CurrentAggroTarget == me && me.Alive, $"and fights ({(me.Alive ? "alive" : "you died")})");
                me.Invulnerable = true;
                if (beaten == 1) { Shot(home, "nemesis"); yield return Wait(.4f); }
                if (beaten == 1)
                {
                    Nemesis.DieForTest();
                    yield return Wait(.5f);
                    Check(Nemesis.Beaten == 2 && Nemesis.Body == null, "beaten again: it goes away and is stronger");
                    continue;
                }
                int gold = inventory.Gold, seals = DungeonContracts.Seals;
                var loot = foe.GetComponent<LootTable>();
                foreach (var step in Kill(foe, me)) yield return step;
                yield return Wait(1f);
                Check(!Nemesis.Known && inventory.Gold > gold && DungeonContracts.Seals > seals, $"revenge: gold +{inventory.Gold - gold}, seals +{DungeonContracts.Seals - seals}");
                var drops = loot != null && loot.ActualDrops != null ? loot.ActualDrops.Select((item, i) => $"{item?.ItemName} ({EquipmentFusion.RankOf(loot.ActualDropsQual[i])})").ToArray() : new string[0];
                log("  on its body: " + string.Join(", ", drops));
                Check(loot != null && loot.ActualDrops.Count(item => item != null && item.RequiredSlot != Item.SlotType.General) >= 2, "two pieces of gear on its body");
                yield return Wait(3f);
                Check(loot != null && loot.gameObject.activeInHierarchy, "the body stays to be looted");
            }
            Nemesis.HitForTest(Ordinary(scene, player).First()); Nemesis.DieForTest();
            Nemesis.Reborn();
            Check(!Nemesis.Known, "a rebirth ends the feud");
        }

        // --- Combos -------------------------------------------------------------------------------------------------------------

        // bossmap=1: the bosses of the area on the small and the large map.
        internal static IEnumerable<object> BossMap(string scene, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            var me = player.Myself;
            me.Invulnerable = true;
            bool used = GameData.UseMap;
            GameData.UseMap = true;
            // With the map off as the game starts, it is asleep.
            foreach (var asleep in Resources.FindObjectsOfTypeAll<Minimap>().Where(one => one.gameObject.scene.IsValid()))
            {
                log($"  the map: {asleep.name}, awake {asleep.gameObject.activeInHierarchy}, camera {asleep.MapCam?.name}, orthographic {asleep.MapCam?.orthographic}, near {asleep.MapCam?.nearClipPlane}");
                asleep.gameObject.SetActive(true);
                asleep.MapCam.gameObject.SetActive(true);
                asleep.MapPar.gameObject.SetActive(true);
            }
            yield return Wait(6f);
            Character[] Bosses() => UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) && DungeonClear.Boss(npc, scene)).Select(npc => npc.GetComponent<Character>()).Where(one => one != null && one.Alive).ToArray();
            var here = Bosses();
            var shown = BossMarkers.ShownForTest().ToArray();
            log($"  bosses here: {string.Join(", ", here.Select(one => DungeonClear.BossName(one.MyNPC)))}");
            log($"  small map: {string.Join(", ", shown.Select(one => one.Name + (one.Pinned ? " (edge)" : "")))}");
            Check(here.Length > 0 && shown.Length >= Math.Min(8, here.Length), $"the small map marks the bosses ({shown.Length} for {here.Length})");
            Check(shown.Count(one => one.Named) == 1, "and names the nearest");
            log($"  seen: {BossMarkers.SeenForTest}");
            Shot(home, "bossmap-small");
            yield return Wait(1f);
            var map = BossMarkers.MapForTest;
            var type = typeof(Minimap);
            Check(map != null, "there is a map");
            if (map == null) yield break;
            // What pressing the map key does.
            AccessTools.Field(type, "bigMap").SetValue(map, true);
            ((GameObject)AccessTools.Field(type, "SmallButtons").GetValue(map)).SetActive(false);
            ((GameObject)AccessTools.Field(type, "BigButtons").GetValue(map)).SetActive(true);
            map.MapCam.orthographicSize = (float)AccessTools.Field(type, "MapSize").GetValue(map);
            ((RectTransform)AccessTools.Field(type, "Mask").GetValue(map)).sizeDelta = new Vector2(500f, 500f);
            ((RectTransform)AccessTools.Field(type, "CircleTrim").GetValue(map)).sizeDelta = new Vector2(505f, 505f);
            yield return Wait(1f);
            shown = BossMarkers.ShownForTest().ToArray();
            log($"  large map: {string.Join(", ", shown.Select(one => one.Name + (one.Pinned ? " (edge)" : "") + (one.Named ? "" : " (name hidden)")))}");
            Check(Bosses().All(boss => shown.Any(one => one.Boss == boss)), $"the large map marks every boss ({shown.Length})");
            log($"  seen: {BossMarkers.SeenForTest}");
            Shot(home, "bossmap-large");
            yield return Wait(1f);
            var target = here.OrderBy(one => (one.transform.position - me.transform.position).sqrMagnitude).First();
            Stand(me, target.transform.position + 14f * Vector3.forward, target.transform.position);
            yield return Wait(2f);
            var mark = BossMarkers.ShownForTest().FirstOrDefault(one => one.Boss == target);
            float off = mark.Boss == null ? -1f : Vector2.Distance(new Vector2(mark.At.x, mark.At.z), new Vector2(target.transform.position.x, target.transform.position.z));
            Check(mark.Boss != null && !mark.Pinned && off >= 0f && off < 2f, $"close by, the mark is where the boss is ({off:0.0} m off)");
            Shot(home, "bossmap-near");
            yield return Wait(1f);
            string fallen = DungeonClear.BossName(target.MyNPC);
            foreach (var step in Kill(target, me)) yield return step;
            yield return Wait(2f);
            Check(BossMarkers.ShownForTest().All(one => one.Boss != target), $"{fallen} is defeated and off the map");
            GameData.UseMap = false;
            yield return Wait(1f);
            Check(!BossMarkers.ShownForTest().Any(), "nothing is drawn with the map off");
            GameData.UseMap = used;
        }

        internal static IEnumerable<object> Combos(Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = EnemyCamps.Paused = Nemesis.Paused = WindUps.Paused = true;
            BossBoons.HoldForTest();
            var me = player.Myself;
            var folk = ClassCombos.Mine;
            Check(folk != ClassCombos.Folk.None, $"a class with combos ({folk})");
            foreach (string text in ClassCombos.Guide(folk.ToString())) log("  " + text);
            var skills = GameData.SkillDatabase.SkillDatabase.Where(skill => skill != null && me.MySkills != null && me.MySkills.KnownSkills.Contains(skill)).ToArray();
            var spells = me.MySpells?.KnownSpells?.Where(spell => spell != null).ToArray() ?? new Spell[0];
            foreach (var group in spells.GroupBy(spell => FusionGameplay.ComboKind(spell, folk))) log($"  {(group.Key is ClassCombos.Kind kind ? ClassCombos.Word(folk, kind) : "none")}: {string.Join(", ", group.Select(spell => spell.SpellName).Take(14))}");
            log("  skills: " + string.Join(", ", skills.Select(skill => $"{skill.SkillName} {(FusionGameplay.ComboKind(skill, folk) is ClassCombos.Kind kind ? ClassCombos.Word(folk, kind) : "none")}")));
            var foe = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, npc.gameObject.scene.name)).Select(npc => npc.GetComponent<Character>()).Where(one => one != null && one.Alive && one.MyStats != null && one.MyNPC != null)
                .OrderByDescending(one => one.MyStats.CurrentMaxHP).FirstOrDefault();
            Check(foe != null, "an enemy");
            if (foe == null) yield break;
            Stand(me, foe.transform.position + 3f * Vector3.back, foe.transform.position);
            foe.MyNPC.ForceAggroOn(me);
            yield return Wait(.6f);
            GameData.PlayerControl.CurrentTarget = foe;
            void Heal() { Mend(player); foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP; }
            // The hotbar slots that continue a combo.
            {
                var places = ExtraHotbars.OwnSlots.ToArray();
                var before = places.Select(ExtraHotbars.EntryOf).ToList();
                // As many of each kind as fit: one of each in turn.
                places[0].ClearMe();
                ClassCombos.Kind? KindOf(Spell spell) { places[0].AssignSpellFromBook(spell); return FusionGameplay.ComboKind(places[0], folk); }
                var bar = FusionGameplay.ComboSpellsForTest(folk).Where(spell => spell != null).Select(spell => (Spell: spell, Kind: KindOf(spell))).Where(one => one.Kind != null)
                    .GroupBy(one => one.Kind).SelectMany(group => group.Select((one, i) => (one.Spell, Turn: i))).OrderBy(one => one.Turn).Select(one => one.Spell).Take(places.Length - 2).ToArray();
                for (int i = 0; i < places.Length; i++) { places[i].ClearMe(); if (i < bar.Length) places[i].AssignSpellFromBook(bar[i]); }
                yield return null;
                // Combos only count in a fight, and an enemy may lose interest.
                void Fight(ClassCombos.Kind kind) { foe.MyNPC.ForceAggroOn(me); Heal(); ClassCombos.Use(kind, foe); }
                var kinds = places.Select(slot => FusionGameplay.ComboKind(slot, folk)).ToArray();
                Check(kinds.Count(one => one != null) == bar.Length && ClassCombos.Kinds(folk).All(one => kinds.Contains(one)), $"{bar.Length} keystones of every kind are on the hotbars");
                ClassCombos.ForgetForTest();
                Check(!ComboHighlights.Lit().Any(), "no slot glows before a combo begins");
                foreach (var combo in ClassCombos.Of(folk))
                {
                    ClassCombos.ForgetForTest();
                    for (int step = 0; step < 2; step++)
                    {
                        Fight(combo.Steps[step]);
                        var sofar = combo.Steps.Take(step + 1).ToArray();
                        var wanted = ClassCombos.Of(folk).Where(one => one.Steps.Take(step + 1).SequenceEqual(sofar)).Select(one => one.Steps[step + 1]).Distinct().ToArray();
                        var lit = ComboHighlights.Lit().Select(one => one.Slot).ToArray();
                        Check(lit.Length > 0 && lit.SequenceEqual(places.Where((slot, i) => kinds[i] is ClassCombos.Kind one && wanted.Contains(one))),
                            $"{combo.Name}, after step {step + 1}: {lit.Length} slots glow ({string.Join(" or ", wanted.Select(one => ClassCombos.Word(folk, one)))})");
                        if (step == 0) Shot(home, $"glow-{folk}-{combo.Name.Replace(" ", "")}");
                        // Game time: a slow picture must not make two uses count as one.
                        yield return new WaitForSeconds(.5f);
                    }
                    int uses = ClassCombos.UsesForTest;
                    Fight(combo.Steps[2]);
                    Check(!ComboHighlights.Lit().Any(), $"{combo.Name}: nothing glows once it is complete (the last ability {(ClassCombos.UsesForTest == uses + 1 ? "counted" : "was ignored")}; {ClassCombos.Status()})");
                    yield return Wait(1.2f);
                }
                ClassCombos.ForgetForTest();
                Fight(ClassCombos.Of(folk)[0].Steps[0]);
                bool glowed = ComboHighlights.Lit().Any();
                yield return Wait(ClassCombos.Between + .5f);
                Check(glowed && !ComboHighlights.Lit().Any(), "the glow ends when the combo runs out");
                ExtraHotbars.Restore(before, ExtraHotbars.Current);
            }
            foreach (var combo in ClassCombos.Of(folk))
            {
                ClassCombos.ForgetForTest();
                Heal();
                int blow = Math.Max(20, foe.MyStats.CurrentMaxHP / 60), sum = 0;
                for (int i = 0; i < combo.Steps.Length; i++)
                {
                    foe.MyNPC.ForceAggroOn(me);
                    ClassCombos.Use(combo.Steps[i], foe);
                    int was = foe.MyStats.CurrentHP;
                    foe.DamageMe(blow, true, GameData.DamageType.Physical, me, false, false, blow);
                    sum += was - foe.MyStats.CurrentHP;
                    if (i == 1) { log("  shown: " + ClassCombos.Status()); Shot(home, $"combo-{folk}-{(combo.Attack ? "attack" : "mend")}"); }
                    if (i < combo.Steps.Length - 1) yield return Wait(.5f);
                }
                player.CurrentHP = player.CurrentMaxHP / 2;
                int half = player.CurrentHP;
                for (float t = Now + 4f; Now < t && ClassCombos.Landed == null;) yield return null;
                Check(ClassCombos.Landed == combo.Name, $"{combo.Name} lands ({ClassCombos.Landed ?? "nothing"})");
                log($"  {combo.Name}: dealt about {sum}, combo {ClassCombos.LastDamage}, health {half} -> {player.CurrentHP}");
                if (combo.Attack) Check(ClassCombos.LastDamage > 0 && ClassCombos.LastDamage <= sum * .3f + 200f, "it deals a modest share");
                else if (combo.Free)
                {
                    yield return Wait(.8f);
                    log("  shown: " + ClassCombos.Status());
                    int mana = player.CurrentMana;
                    var (first, second) = FusionGameplay.ComboFreeForTest();
                    player.CurrentMana = mana;
                    Check(folk == ClassCombos.Folk.Paladin ? first == 5 && second == 0 : folk == ClassCombos.Folk.Reaver ? first == 8 && second == 3 : first == 40 && second == 40, $"one attack is free, the next is not ({first}, then {second})");
                }
                else Check(player.CurrentHP > half, "it mends you");
                // Again at once: it rests.
                ClassCombos.Use(combo.Steps[0], foe);
                Check(ClassCombos.Status().IndexOf(combo.Name + ":", StringComparison.Ordinal) < 0, $"{combo.Name} rests first");
                yield return Wait(.5f);
            }
            var attack = ClassCombos.Of(folk)[0];
            ClassCombos.ForgetForTest();
            ClassCombos.Use(attack.Steps[0], foe); yield return Wait(.45f);
            ClassCombos.Use(attack.Steps[2], foe); yield return Wait(.45f);
            ClassCombos.Use(attack.Steps[1], foe); yield return Wait(1.1f);
            Check(ClassCombos.Landed != attack.Name, "the wrong order does nothing");
            // Really cast: each keystone counts once, and three in the right order land the combo.
            FusionGameplay.BoonLearnForTest();
            var own = FusionGameplay.BoonKeystones().Select(one => (one.Key, one.Name, Kind: FusionGameplay.ComboKind(one.Key, folk))).ToArray();
            log("  cast for real, of: " + string.Join(", ", own.Select(one => one.Name)));
            ClassCombos.ForgetForTest();
            int cast = 0;
            var steps = attack.Steps.Where(step => own.Any(one => one.Kind == step)).ToArray();
            foreach (var step in steps)
                foreach (var one in own.Where(one => one.Kind == step))
                {
                    for (float t = Now + 4f; Now < t && FusionGameplay.BoonBusyForTest;) { Heal(); yield return null; }
                    Heal();
                    player.CurrentMana = player.GetCurrentMaxMana();
                    Stand(me, foe.transform.position + 2.5f * Vector3.back, foe.transform.position);
                    foe.MyNPC.ForceAggroOn(me);
                    GameData.PlayerControl.CurrentTarget = foe;
                    FusionGameplay.BoonReadyForTest();
                    int uses = ClassCombos.UsesForTest;
                    if (!FusionGameplay.BoonCastForTest(one.Key)) { log($"  {one.Name} was not cast"); continue; }
                    for (float t = Now + 2.2f; Now < t;) { Heal(); yield return null; }
                    int counted = ClassCombos.UsesForTest - uses;
                    log($"  {one.Name} ({ClassCombos.Word(folk, step)}): counted {counted}, now {ClassCombos.Status()}");
                    Check(counted == 1, $"{one.Name} counts once ({counted})");
                    cast++;
                    break;
                }
            if (steps.Length == 3 && cast == 3) Check(ClassCombos.Landed == attack.Name && ClassCombos.LastDamage > 0, $"three real casts land {attack.Name} ({ClassCombos.Landed ?? "nothing"}, {ClassCombos.LastDamage})");
            else log($"  only {cast} of its 3 kinds could be cast by this character");
            foreach (var one in ClassCombos.Kinds(folk)) log($"  sheet, {ClassCombos.Word(folk, one)}: {FusionGameplay.ComboAbilities(folk).Count(entry => entry.Kind == one && entry.Mine)} mine of {FusionGameplay.ComboAbilities(folk).Count(entry => entry.Kind == one)}");
            Check(ClassCombos.Kinds(folk).All(one => FusionGameplay.ComboAbilities(folk).Any(entry => entry.Kind == one && entry.Mine)), "this character has an ability of each kind");
            // Real keystones report themselves.
            ClassCombos.ForgetForTest();
            var keys = FusionGameplay.BoonKeystones().Select(one => (one.Key, one.Name, Kind: FusionGameplay.ComboKind(one.Key, folk))).ToArray();
            log("  keystones: " + string.Join(", ", keys.Select(one => $"{one.Name} {(one.Kind is ClassCombos.Kind kind ? ClassCombos.Word(folk, kind) : "none")}")));
            var each = FusionGameplay.ComboKeysForTest(folk).Select(key => FusionGameplay.ComboKind(key, folk)).ToArray();
            log($"  all {each.Length} keystones: " + string.Join(", ", each.GroupBy(kind => kind).Select(group => $"{group.Count()} {(group.Key is ClassCombos.Kind kind ? ClassCombos.Word(folk, kind) : "none")}")));
            Check(each.Length >= 40 && each.All(kind => kind != null) && ClassCombos.Of(folk).SelectMany(combo => combo.Steps).All(step => each.Contains(step)), "every keystone has a place in the combos");
        }
    }
}
