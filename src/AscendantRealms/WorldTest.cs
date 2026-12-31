using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    // world=1 in the live test: in an outdoor zone every zone event is started, fought, ignored and left; in a dungeon every
    // twist is measured on real enemies and real loot tables.
    internal static class WorldTest
    {
        private static readonly List<int> Awards = new List<int>();
        private static void RecordExperience(int __0) => Awards.Add(__0);

        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Harmony harmony, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = true;
            ZoneEvents.Paused = true;
            harmony.Patch(AccessTools.GetDeclaredMethods(typeof(GameData)).First(method => method.Name == "AddExperience"),
                prefix: new HarmonyMethod(typeof(WorldTest), nameof(RecordExperience)));
            harmony.Patch(AccessTools.GetDeclaredMethods(typeof(Stats)).First(method => method.Name == "EarnedXP"),
                prefix: new HarmonyMethod(typeof(WorldTest), nameof(RecordExperience)));
            Schedule(tier, log, Check);
            Check(ZoneEvents.RoundTrips(), "a zone event survives its co-op message, and a damaged one is ignored");
            return DungeonClear.IsOutdoor(scene) ? Events(scene, player, home, log, Check) : Twists(scene, tier, player, home, log, Check);
        }

        private static void Schedule(int tier, Action<string> log, Action<bool, string> Check)
        {
            var dungeons = TravelZones.All.Select(area => area.Scene).Where(DungeonClear.IsDungeon).ToArray();
            long today = DungeonTwists.Today;
            foreach (string dungeon in dungeons) log($"  {dungeon}: {DungeonTwists.For(dungeon, today)}, tomorrow {DungeonTwists.For(dungeon, today + 1)}");
            if (tier == 0) dungeons = dungeons.Where(zone => zone != DungeonLoot.IslandTombScene).ToArray();
            Check(dungeons.All(zone => DungeonTwists.For(zone, today) != DungeonTwists.Twist.None
                && DungeonTwists.For(zone, today) != DungeonTwists.For(zone, today + 1)), "every dungeon has a twist, and another one tomorrow");
            Check(dungeons.Where(DungeonLoot.HasTable).All(zone => Enumerable.Range(0, 6).Select(i => DungeonTwists.For(zone, today + i)).Distinct().Count() == 6), "six days bring all six twists");
            Check(dungeons.Where(zone => !DungeonLoot.HasTable(zone)).All(zone => Enumerable.Range(0, 6).All(i => (int)DungeonTwists.For(zone, today + i) <= 3)),
                "dungeons without gear of their own have no gear twist");
            Check((DungeonTwists.For(DungeonLoot.IslandTombScene, today) == DungeonTwists.Twist.None) == (tier == 0) && DungeonTwists.For("Azure", today) == DungeonTwists.Twist.None, "no twist outdoors, nor in the Island Tomb in normal mode");
        }

        private static void Strike(Character who, Character from, int turn, int amount)
        {
            if (turn % 3 == 0) who.MagicDamageMe(amount, true, GameData.DamageType.Magic, from, 0f, 0);
            else if (turn % 3 == 1) who.DamageMe(amount, true, GameData.DamageType.Physical, from, false, false, 0);
            else who.MagicDamageMe(amount, true, GameData.DamageType.Poison, from, 0f, 0);
        }

        // The game takes a moment to finish those an event brings.
        private static IEnumerable<object> Ready(ZoneEvents.Kind kind)
        {
            int wanted = kind == ZoneEvents.Kind.Warlord ? 1 : 3;
            for (float until = Time.realtimeSinceStartup + 6f; Time.realtimeSinceStartup < until && ZoneEvents.Running && ZoneEvents.Enemies.Count() < wanted;) yield return null;
        }

        private static IEnumerable<object> KillAll(Character by)
        {
            foreach (var foe in ZoneEvents.Enemies.ToArray())
                for (int i = 0; i < 90 && foe != null && foe.Alive; i++) { Strike(foe, by, i, foe.MyStats.CurrentMaxHP * 10); yield return null; }
            yield return new WaitForSecondsRealtime(.4f);
        }

        private static bool Stand(Character caster, Vector3 near)
        {
            if (!NavMesh.SamplePosition(near, out var spot, 8f, NavMesh.AllAreas)) return false;
            caster.transform.position = spot.position + .2f * Vector3.up;
            Physics.SyncTransforms();
            return true;
        }

        // --- Zone events ------------------------------------------------------------------------------------------------------

        private static IEnumerable<object> Events(string scene, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            var caster = player.Myself;
            var start = caster.transform.position;
            var results = new List<(ZoneEvents.Kind Kind, ZoneEvents.Outcome Outcome, bool Paid)>();
            ZoneEvents.Finished += (kind, outcome, paid) => results.Add((kind, outcome, paid));
            var inventory = GameData.PlayerInv;

            // By itself: the clock runs outdoors and starts one.
            ZoneEvents.Paused = false;
            ZoneEvents.Wait = -1f;
            yield return new WaitForSecondsRealtime(.5f);
            Check(ZoneEvents.Wait > ZoneEvents.MinimumWait - 5f && ZoneEvents.Wait <= ZoneEvents.MaximumWait, $"the next event is 5 to 8 minutes away ({ZoneEvents.Wait:0} s)");
            ZoneEvents.Wait = .5f;
            float until = Time.realtimeSinceStartup + 25f;
            while (Time.realtimeSinceStartup < until && !ZoneEvents.Running) yield return null;
            Check(ZoneEvents.Running, "an event starts by itself");
            log($"By itself: {ZoneEvents.State}");
            ZoneEvents.Paused = true;
            ZoneEvents.Reset();

            foreach (var group in UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) && npc.GetComponent<Stats>() != null)
                .GroupBy(npc => npc.NPCName))
            {
                var one = group.First();
                var agent = one.GetComponent<UnityEngine.AI.NavMeshAgent>();
                log($"  zone enemy {group.Key} x{group.Count()}: level {one.GetComponent<Stats>().Level}, run speed {string.Join("/", group.Select(npc => npc.GetComponent<Stats>().RunSpeed).Distinct())}, agent {agent != null && agent.enabled}");
            }
            foreach (var kind in new[] { ZoneEvents.Kind.Invasion, ZoneEvents.Kind.Ritual, ZoneEvents.Kind.Warlord })
            {
                Stand(caster, start);
                yield return new WaitForSecondsRealtime(.5f);
                bool began = false;
                for (int i = 0; i < 5 && !began; i++) { began = ZoneEvents.Start(kind, kind == ZoneEvents.Kind.Warlord && scene == "SaltedStrand" ? "Prioress" : null); yield return null; }
                Check(began, $"{kind}: starts");
                if (!began) continue;
                foreach (var step in Ready(kind)) yield return step;
                var state = ZoneEvents.State.Value;
                float distance = Vector3.Distance(state.At, caster.transform.position);
                var foes = ZoneEvents.Enemies.ToArray();
                log($"{kind}: {distance:0} m away, {state.Total} enemies, {state.Left:0} s: " + string.Join(", ", foes.Select(foe => $"{foe.MyStats.MyName} {foe.MyStats.Level}")));
                Check(UnityEngine.Object.FindObjectsOfType<Zoneline>().SelectMany(exit => exit.GetComponentsInChildren<Collider>())
                    .All(exit => exit.bounds.SqrDistance(state.At) >= 100f), $"{kind}: not on a way out of the zone");
                Check(distance >= 34f && distance <= 95f, $"{kind}: near the player, not on top ({distance:0} m)");
                Check(foes.Length == (kind == ZoneEvents.Kind.Warlord ? 1 : 3), $"{kind}: the first enemies are called ({foes.Length})");
                Check(foes.All(foe => Vector3.Distance(foe.transform.position, state.At) < 40f), $"{kind}: they are at the place");
                var before = foes.Select(foe => foe.transform.position).ToArray();
                float health = foes[0].MyStats.CurrentMaxHP;
                yield return new WaitForSecondsRealtime(1.2f);
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-event-{kind}-far.png"));
                yield return new WaitForSecondsRealtime(7f);
                float moved = foes.Select((foe, i) => Vector3.Distance(foe.transform.position, before[i])).Max();
                // Casters first stop to buff themselves and rest.
                float walking = Time.realtimeSinceStartup;
                while (kind != ZoneEvents.Kind.Ritual && moved <= 3f && Time.realtimeSinceStartup - walking < 30f)
                {
                    yield return new WaitForSecondsRealtime(.5f);
                    moved = foes.Select((foe, i) => Vector3.Distance(foe.transform.position, before[i])).Max();
                }
                log($"  on the way after {8.2f + Time.realtimeSinceStartup - walking:0} s");
                foreach (var foe in foes)
                {
                    var agent = foe.GetComponent<UnityEngine.AI.NavMeshAgent>();
                    log($"  {foe.MyStats.MyName}: run speed {foe.MyStats.RunSpeed}/{foe.MyStats.actualRunSpeed}, agent {(agent == null ? "none" : $"on {agent.enabled} mesh {agent.isOnNavMesh} speed {agent.speed} stopped {agent.isStopped} path {agent.hasPath}")},"
                        + $" mana {foe.MyStats.CurrentMana}, health {foe.MyStats.CurrentHP}/{foe.MyStats.CurrentMaxHP}, target {foe.MyNPC.CurrentAggroTarget?.name}");
                }
                log($"  walked up to {moved:0.0} m; from the place: " + string.Join(", ", foes.Select(foe => Vector3.Distance(foe.transform.position, ZoneEvents.State.Value.At).ToString("0.0"))));
                if (kind != ZoneEvents.Kind.Ritual) Check(moved > 3f, $"{kind}: they walk ({moved:0.0} m)");
                else Check(foes.All(foe => Vector3.Distance(foe.transform.position, state.At) < 7f), "Ritual: the channelers stay at the circle");
                if (kind == ZoneEvents.Kind.Warlord)
                {
                    var traits = Champions.TraitsOf(foes[0]);
                    log($"  {Champions.Rank(traits)}, {health:0} health");
                    Check((traits & Champions.Trait.Warlord) != 0 && Champions.Title(traits).Split(' ').Length == 2, "Warlord: two traits");
                }

                // Up close.
                Stand(caster, ZoneEvents.State.Value.At + 9f * Vector3.back);
                caster.transform.LookAt(new Vector3(ZoneEvents.State.Value.At.x, caster.transform.position.y, ZoneEvents.State.Value.At.z));
                yield return new WaitForSecondsRealtime(2f);
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-event-{kind}-near.png"));
                yield return new WaitForSecondsRealtime(.5f);

                int gold = inventory.Gold, seals = DungeonContracts.Seals;
                Awards.Clear();
                results.Clear();
                var warlordLoot = foes[0] != null ? foes[0].GetComponent<LootTable>() : null;
                foreach (var step in KillAll(caster)) yield return step;
                if (kind == ZoneEvents.Kind.Invasion)
                {
                    Check(ZoneEvents.Running && ZoneEvents.State?.Wave == 2, $"Invasion: a second wave comes ({ZoneEvents.State})");
                    Check(results.Count == 0, "Invasion: not over after the first wave");
                    foreach (var step in Ready(kind)) yield return step;
                    foreach (var step in KillAll(caster)) yield return step;
                }
                Check(results.Count == 1 && results[0].Outcome == ZoneEvents.Outcome.Won && results[0].Paid, $"{kind}: won and paid ({string.Join(", ", results)})");
                Check(!ZoneEvents.Running, $"{kind}: over");
                log($"  gold +{inventory.Gold - gold}, seals +{DungeonContracts.Seals - seals}, experience {string.Join(",", Awards)}");
                Check(DungeonContracts.Seals - seals == (kind == ZoneEvents.Kind.Warlord ? 2 : 1) && inventory.Gold > gold && Awards.Count > 0, $"{kind}: gold, experience and seals");
                if (kind == ZoneEvents.Kind.Warlord)
                    Check(warlordLoot != null && warlordLoot.ActualDrops.Any(item => item != null && item.RequiredSlot != Item.SlotType.General), "Warlord: carries gear");
            }

            // Ignored: the enemies go home, unpaid.
            foreach (var kind in new[] { ZoneEvents.Kind.Invasion, ZoneEvents.Kind.Ritual })
            {
                Stand(caster, start);
                yield return new WaitForSecondsRealtime(.5f);
                bool began = false;
                for (int i = 0; i < 5 && !began; i++) { began = ZoneEvents.Start(kind); yield return null; }
                Check(began, $"{kind}: starts again");
                if (!began) continue;
                foreach (var step in Ready(kind)) yield return step;
                var foes = ZoneEvents.Enemies.ToArray();
                yield return new WaitForSecondsRealtime(3f);
                results.Clear();
                int seals = DungeonContracts.Seals;
                log($"  {kind} to be ignored, {Vector3.Distance(ZoneEvents.State.Value.At, caster.transform.position):0} m away: " + string.Join(", ", foes.Select(foe => $"{foe.MyStats.MyName} after {(foe.MyNPC.CurrentAggroTarget == null ? "nobody" : foe.MyNPC.CurrentAggroTarget.name)}")));
                // An event does not run out while its enemies are after someone, and these may have noticed the character.
                ZoneEvents.Expire();
                for (float calm = Time.realtimeSinceStartup + .5f; Time.realtimeSinceStartup < calm;)
                {
                    foreach (var foe in foes) if (foe != null && foe.MyNPC != null) { foe.MyNPC.AggroTable?.Clear(); foe.MyNPC.CurrentAggroTarget = null; }
                    yield return null;
                }
                Check(results.Count == 1 && results[0].Outcome == ZoneEvents.Outcome.Lost && !results[0].Paid && DungeonContracts.Seals == seals, $"{kind}: ignored, it ends without a reward");
                var from = foes.Select(foe => foe.transform.position).ToArray();
                int mana = foes.Sum(foe => foe.MyStats.CurrentMana);
                yield return new WaitForSecondsRealtime(7f);
                float moved = foes.Select((foe, i) => foe == null ? 0f : Vector3.Distance(foe.transform.position, from[i])).Max();
                // Casters first stop to buff themselves and rest.
                for (float rest = Time.realtimeSinceStartup + 30f; moved <= 2f && Time.realtimeSinceStartup < rest;)
                {
                    yield return new WaitForSecondsRealtime(.5f);
                    moved = foes.Select((foe, i) => foe == null ? 0f : Vector3.Distance(foe.transform.position, from[i])).Max();
                }
                Check(foes.All(foe => foe != null && foe.Alive) && (moved > 2f || foes.Sum(foe => foe.MyStats.CurrentMana) > mana), $"{kind}: the survivors walk off ({moved:0.0} m; {string.Join(", ", foes.Where(foe => foe != null).Select(foe => $"mana {foe.MyStats.CurrentMana}, rest {ZoneEvents.Rest(foe.MyNPC):0}, after {foe.MyNPC.CurrentAggroTarget?.name}, stopped {foe.GetComponent<UnityEngine.AI.NavMeshAgent>().isStopped}"))})");
                Check(foes.All(foe => Champions.IsChampion(foe) == (kind == ZoneEvents.Kind.Ritual)), kind == ZoneEvents.Kind.Ritual ? "a finished ritual makes champions" : "ignored invaders stay ordinary");
            }

            // Won by others far away from the player.
            Stand(caster, start);
            if (ZoneEvents.Start(ZoneEvents.Kind.Ritual) || ZoneEvents.Start(ZoneEvents.Kind.Ritual))
            {
                foreach (var step in Ready(ZoneEvents.Kind.Ritual)) yield return step;
                results.Clear();
                caster.transform.position = ZoneEvents.State.Value.At + 150f * Vector3.up;
                foreach (var foe in ZoneEvents.Enemies.ToArray())
                    for (int i = 0; i < 90 && foe != null && foe.Alive; i++) Strike(foe, caster, i, foe.MyStats.CurrentMaxHP * 10);
                Stand(caster, start + Vector3.zero);
                // Without the sync the character controller can put the character straight back.
                for (int i = 0; i < 3; i++) { caster.transform.position = start + 400f * Vector3.up; Physics.SyncTransforms(); yield return null; }
                Stand(caster, start);
                Check(results.Count == 1 && !results[0].Paid, $"no reward from far away ({string.Join(", ", results)})");
            }
            else log("no third ritual could start");
            ZoneEvents.Reset();
            Check(!ZoneEvents.Running, "leaving clears the event");
        }

        // --- Dungeon twists -----------------------------------------------------------------------------------------------------

        private static IEnumerable<object> Twists(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            var caster = player.Myself;
            NPC[] All() => UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc)
                && npc.GetComponent<Character>() is Character foe && foe.Alive && foe.MyStats != null && !foe.Invulnerable && !Champions.IsChampion(foe)).ToArray();
            Check(DungeonTwists.Active == DungeonTwists.For(scene, DungeonTwists.Today), $"today's twist is on ({DungeonTwists.Active})");
            yield return new WaitForSecondsRealtime(1f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-twist-panel.png"));
            yield return new WaitForSecondsRealtime(.6f);
            DungeonTwists.Follow(scene, DungeonTwists.Today + 1);
            Check(DungeonTwists.Active == DungeonTwists.For(scene, DungeonTwists.Today + 1), "a co-op guest follows the zone owner's day");

            // One that spells can hurt: some are immune or friendly to the player.
            bool Hurts(Character one)
            {
                int full = one.MyStats.CurrentHP, result = 0;
                for (int i = 0; i < 40; i++)
                {
                    result = one.MagicDamageMe(20, true, GameData.DamageType.Magic, caster, 0f, 20);
                    if (one.MyStats.CurrentHP < full) { one.MyStats.CurrentHP = full; return true; }
                }
                log($"  spells do not hurt {one.MyStats.MyName}: result {result}, faction {one.MyFaction}, magic resist {one.MyStats.GetCurrentMR()}, charmed {one.MyStats.Charmed}, shield {one.MyStats.SpellShield}, taken {one.MyStats.CombatStance?.DamageTakenMod}, amplify {one.MyStats.AmplifyDmg}");
                return false;
            }
            var foe = All().Where(npc => !DungeonClear.Boss(npc, scene)).Select(npc => npc.GetComponent<Character>()).First(Hurts);
            var boss = All().Where(npc => DungeonClear.Boss(npc, scene)).Select(npc => npc.GetComponent<Character>()).FirstOrDefault();
            // Total damage of many equal hits, so the game's own spread averages out.
            float Hits(Character target, Character from, int amount)
            {
                bool shielded = target.Invulnerable;
                target.Invulnerable = false;
                long total = 0;
                for (int i = 0; i < 2000; i++)
                {
                    target.MyStats.CurrentHP = target.MyStats.CurrentMaxHP;
                    target.MagicDamageMe(amount, target != caster, GameData.DamageType.Magic, from, 0f, amount);
                    total += target.MyStats.CurrentMaxHP - target.MyStats.CurrentHP;
                }
                target.MyStats.CurrentHP = target.MyStats.CurrentMaxHP;
                target.Invulnerable = shielded;
                return total;
            }
            int blow = Math.Max(20, player.CurrentMaxHP / 20), poke = Math.Max(20, foe.MyStats.CurrentMaxHP / 20);
            IEnumerable<object> Use(DungeonTwists.Twist twist) { DungeonTwists.Force(twist); yield return new WaitForSecondsRealtime(2.2f); }

            foreach (var step in Use(DungeonTwists.Twist.None)) yield return step;
            float plainIn = Hits(caster, foe, blow), plainOut = Hits(foe, caster, poke), plainBossIn = boss ? Hits(caster, boss, blow) : 1f, plainBossOut = boss ? Hits(boss, caster, poke) : 1f;
            var delay = AccessTools.FieldRefAccess<Stats, float>("ActualMHAtkDelay");
            var reset = AccessTools.DeclaredMethod(typeof(Stats), "ResetMHAtkDelay", new[] { typeof(bool), typeof(float) });
            float Delay() { reset.Invoke(foe.MyStats, new object[] { false, 0f }); return delay(foe.MyStats); }
            float plainDelay = Delay();
            int plainXp = Champions.NormalExperience(foe);
            log($"No twist: {plainIn} in, {plainOut} out, boss {plainBossIn} in, {plainBossOut} out, attack delay {plainDelay}, experience {plainXp}");
            void Near(float value, float wanted, string what) => Check(Mathf.Abs(value - wanted) < .05f, $"{what} ({value:0.00}, wanted {wanted:0.00})");

            foreach (var step in Use(DungeonTwists.Twist.Brutal)) yield return step;
            Near(Hits(caster, foe, blow) / plainIn, DungeonTwists.BrutalDamage, "Brutal: enemies hit harder");
            Near(Hits(foe, caster, poke) / plainOut, 1f, "Brutal: they take the same damage");
            Check(DungeonTwists.ChampionChance(.05f) == .1f, "Brutal: champions twice as common");

            foreach (var step in Use(DungeonTwists.Twist.Fortified)) yield return step;
            Near(Hits(foe, caster, poke) / plainOut, DungeonTwists.FortifiedDamage, "Fortified: enemies take less damage");
            Near(Hits(caster, foe, blow) / plainIn, 1f, "Fortified: they hit the same");
            var purse = foe.GetComponent<LootTable>();
            int coins = purse.MyGold;
            purse.MyGold = 50;
            DungeonTwists.EnrichGold(foe, purse);
            Check(purse.MyGold == 100, "Fortified: twice the gold");
            purse.MyGold = coins;

            foreach (var step in Use(DungeonTwists.Twist.Bloodthirsty)) yield return step;
            foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP / 2;
            int hurt = foe.MyStats.CurrentHP;
            caster.Invulnerable = false;
            player.CurrentHP = player.CurrentMaxHP;
            caster.MagicDamageMe(20, false, GameData.DamageType.Magic, foe, 0f, 20);
            caster.Invulnerable = true;
            player.CurrentHP = player.CurrentMaxHP;
            log($"  healed {foe.MyStats.CurrentHP - hurt} of {foe.MyStats.CurrentMaxHP}");
            Check(foe.MyStats.CurrentHP > hurt, "Bloodthirsty: hits heal enemies");
            foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;

            foreach (var step in Use(DungeonTwists.Twist.Tyrannical)) yield return step;
            if (boss != null)
            {
                Near(Hits(caster, boss, blow) / plainBossIn, DungeonTwists.TyrantDamage, "Tyrannical: bosses hit harder");
                Near(Hits(boss, caster, poke) / plainBossOut, DungeonTwists.TyrantGuard, "Tyrannical: bosses take less damage");
                Near(Hits(caster, foe, blow) / plainIn, 1f, "Tyrannical: ordinary enemies are unchanged");
            }

            foreach (var step in Use(DungeonTwists.Twist.Desperate)) yield return step;
            Near(Hits(caster, foe, blow) / plainIn, 1f, "Desperate: healthy enemies hit the same");
            foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP / 5;
            Near(Hits(caster, foe, blow) / plainIn, DungeonTwists.DesperateDamage, "Desperate: badly hurt enemies hit harder");
            foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
            var pieces = Enumerable.Range(0, 20).Select(_ => DungeonTwists.ChestPiece(scene, tier)).ToArray();
            log("  chest pieces: " + string.Join(", ", pieces.Take(6).Select(piece => piece == null ? "none" : piece.ItemName)));
            Check(pieces.All(piece => DungeonLoot.IsDungeonGear(piece) && DungeonLoot.ItemTier(piece) == tier), "Desperate: the chest holds a piece of this tier");

            // Last, because the raised experience stays on these enemies.
            foreach (var step in Use(DungeonTwists.Twist.Relentless)) yield return step;
            Near(Delay() / plainDelay, DungeonTwists.RelentlessDelay, "Relentless: enemies attack faster");
            Near((float)Champions.NormalExperience(foe) / plainXp, 1f + DungeonTwists.RelentlessExperience, "Relentless: more experience");
            Check(DungeonTwists.ChestPiece(scene, tier) == null, "only Desperate adds to the chest");

            // Real loot tables, rolled many times.
            var tables = All().Where(npc => npc.GetComponent<LootTable>() is LootTable table && DungeonLoot.InLootGroup(table)).ToArray();
            (int Gear, int Signatures) Roll(LootTable from, int rolls)
            {
                var drops = from.ActualDrops; var qualities = from.ActualDropsQual;
                int gear = 0, signatures = 0;
                for (int i = 0; i < rolls; i++)
                {
                    from.ActualDrops = new List<Item>(); from.ActualDropsQual = new List<int>();
                    DungeonLoot.ReplaceRolledGear(from, tier);
                    if (from.ActualDrops.Any(item => DungeonLoot.IsDungeonGear(item) && item.Lore?.Contains(" signature · ") != true)) gear++;
                    if (from.ActualDrops.Any(item => item?.Lore?.Contains(" signature · ") == true)) signatures++;
                }
                from.ActualDrops = drops; from.ActualDropsQual = qualities;
                return (gear, signatures);
            }
            var ordinary = tables.FirstOrDefault(npc => !DungeonClear.Boss(npc, scene))?.GetComponent<LootTable>();
            var great = tables.FirstOrDefault(npc => DungeonClear.Boss(npc, scene))?.GetComponent<LootTable>();
            foreach (var step in Use(DungeonTwists.Twist.None)) yield return step;
            int usualGear = ordinary ? Roll(ordinary, 12000).Gear : 0;
            yield return null;
            int usualSignatures = great ? Roll(great, 4000).Signatures : 0;
            foreach (var step in Use(DungeonTwists.Twist.Bloodthirsty)) yield return step;
            int moreGear = ordinary ? Roll(ordinary, 12000).Gear : 0;
            foreach (var step in Use(DungeonTwists.Twist.Tyrannical)) yield return step;
            int moreSignatures = great ? Roll(great, 4000).Signatures : 0;
            log($"Gear from ordinary enemies {usualGear} -> {moreGear} of 12000, signatures from bosses {usualSignatures} -> {moreSignatures} of 4000");
            if (ordinary) Check(moreGear > usualGear * 1.2f && moreGear < usualGear * 1.85f, "Bloodthirsty: gear drops half again as often");
            if (great) Check(moreSignatures > usualSignatures * 1.75f && moreSignatures < usualSignatures * 2.25f, "Tyrannical: signatures drop twice as often");

            // The dungeon finder shows it.
            DungeonTwists.Force(null);
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            if (plugin == null) yield break;
            plugin.ShowFinderForTest(TravelZones.Find(scene));
            yield return new WaitForSecondsRealtime(1f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-twist-finder.png"));
            yield return new WaitForSecondsRealtime(.8f);
            plugin.ShowFinderForTest(null);
        }
    }
}
