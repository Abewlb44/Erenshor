using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    // journal=1 in the live test: the zone's goals, its secret boss called the way a player would, its relic, and the reward.
    internal static class JournalTest
    {
        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            var caster = player.Myself;
            var start = caster.transform.position;
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            var area = TravelZones.Find(scene);
            var secret = SecretBosses.In(scene);
            // The test character's bags fill up from one test to the next.
            foreach (var full in GameData.PlayerInv.StoredSlots.Where(slot => slot != null && !slot.TrashSlot && slot.MyItem != GameData.PlayerInv.Empty).Reverse().Take(16))
            {
                full.MyItem = GameData.PlayerInv.Empty;
                full.Quantity = 0;
                full.UpdateSlotImage();
            }

            Check(ZoneJournal.Zones("").All(zone => SecretBosses.In(zone.Scene) != null), "every journal zone has a secret boss: missing "
                + string.Join(", ", ZoneJournal.Zones("").Where(zone => SecretBosses.In(zone.Scene) == null).Select(zone => zone.Scene)));
            log($"{ZoneJournal.Zones("").Length} journal zones; not listed: " + string.Join(", ", TravelZones.All.Where(zone => !ZoneJournal.Listed(zone)).Select(zone => zone.Scene)));
            Check(SecretBosses.Scenes.All(name => TravelZones.Find(name) != null), "every secret boss has a real zone");

            foreach (int at in new[] { 0, 1, 5, 10 })
            {
                var relics = SecretBosses.Scenes.Select(name => (Scene: name, Item: DungeonLoot.SecretRelic(name, at))).ToArray();
                Check(relics.All(relic => relic.Item != null && relic.Item.ItemIcon != null), $"tier {at}: every zone has a relic with an icon");
                Check(relics.Select(relic => relic.Item?.ItemName).Distinct().Count() == relics.Length && !relics.Any(relic => relic.Item != null && relic.Item.ItemName.Any(char.IsDigit)), $"tier {at}: their names differ and hold no numbers");
                Check(relics.All(relic => DungeonLoot.IsDungeonGear(relic.Item) && DungeonLoot.ItemTier(relic.Item) == at), $"tier {at}: known as gear of this tier");
                Check(relics.All(relic => GameData.ItemDB.GetItemByID(relic.Item.Id) == relic.Item), $"tier {at}: they load from a save");
                Check(relics.All(relic => DungeonLoot.ItemAffixes(relic.Item).Count == 4), $"tier {at}: four affixes");
                Check(relics.All(relic => EquipmentFusion.CanFuse(relic.Item)), $"tier {at}: they can be fused");
                if (at == 0 || at == 5)
                    foreach (var (name, item) in relics)
                        log($"  T{at} {name}: {item.ItemName} [{item.RequiredSlot}] level {item.ItemLevel}, {item.HP} hp, {item.Mana} mana, {item.AC} ac, {item.Str}/{item.End}/{item.Dex}/{item.Agi}/{item.Int}/{item.Wis}/{item.Cha}, resists {item.MR}/{item.ER}/{item.PR}/{item.VR}");
                yield return null;
            }

            ZoneJournal.Forget(scene);
            float until = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < until && !ZoneJournal.Of(scene).Visited) yield return null;
            var page = ZoneJournal.Of(scene);
            Check(page.Visited && page.Total >= 2 && page.Done == 0, $"arriving fills in the zone's goals ({page.Total})");
            foreach (var (goal, _, needed) in page.Goals) log($"  goal: {ZoneJournal.Describe(goal, needed)}");
            log("  named: " + string.Join(", ", page.Known));
            Check(!ZoneJournal.Claim(area, out _), "no reward before the goals are done");
            // Every tier asks more than the one before and pays more.
            bool harder = true, richer = true;
            for (int at = 0; at <= TierLadder.Highest; at++)
            {
                var (mine, pay) = (ZoneJournal.Of(scene, at), ZoneJournal.RewardOf(area, player, at));
                log($"  {TierLadder.TierName(at)}: {string.Join(", ", mine.Goals.Select(goal => ZoneJournal.Describe(mine, goal.Goal, goal.Needed)))}; keepsake +{ZoneJournal.KeepsakeRank(at)}, {pay.Seals} seals, {pay.Gold} gold");
                if (at == 0) continue;
                var (less, paid) = (ZoneJournal.Of(scene, at - 1), ZoneJournal.RewardOf(area, player, at - 1));
                harder &= mine.Visited && mine.NeedEnemies > less.NeedEnemies && less.Goals.All(goal => mine.Goals.Any(one => one.Goal == goal.Goal && one.Needed >= goal.Needed)) && mine.NeedMedal >= less.NeedMedal;
                richer &= pay.Seals > paid.Seals && pay.Gold > paid.Gold && DungeonLoot.Keepsake(scene, at).Id != DungeonLoot.Keepsake(scene, at - 1).Id && ZoneJournal.KeepsakeRank(at) >= ZoneJournal.KeepsakeRank(at - 1);
            }
            Check(harder, "each tier asks for more than the one before");
            Check(richer, "and pays more, with a keepsake of its own");
            IEnumerable<object> Shot(string name)
            {
                plugin.ShowZoneJournalForTest(area);
                yield return new WaitForSecondsRealtime(.8f);
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-journal-{name}.png"));
                yield return new WaitForSecondsRealtime(.6f);
                plugin.ShowFinderForTest(null);
            }
            foreach (var step in Shot("new")) yield return step;

            // The condition, the way a player meets it.
            NPC[] Alive() => UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc)
                && npc.GetComponent<Character>() is Character foe && foe.Alive && foe.MyStats != null && foe.MyStats.CurrentHP > 0 && !Champions.IsSecret(foe)).ToArray();
            IEnumerable<object> Slay(Character foe)
            {
                if (foe == null) yield break;
                if (NavMesh.SamplePosition(foe.transform.position, out var spot, 8f, NavMesh.AllAreas)) caster.transform.position = spot.position + .2f * Vector3.up;
                bool shielded = foe.Invulnerable;
                foe.Invulnerable = false;
                // As in the game, only a kill by someone the enemy was fighting counts.
                foreach (var step in Engage(foe)) yield return step;
                for (int i = 0; i < 90 && foe != null && foe.Alive; i++)
                {
                    // A jump can be undone at any time, and only a kill close by counts.
                    if (Vector3.Distance(foe.transform.position, caster.transform.position) > 25f)
                    {
                        if (NavMesh.SamplePosition(foe.transform.position, out var again, 8f, NavMesh.AllAreas)) caster.transform.position = again.position + .2f * Vector3.up;
                        Physics.SyncTransforms();
                        yield return null;
                        if (foe == null || Vector3.Distance(foe.transform.position, caster.transform.position) > 25f) continue;
                    }
                    int amount = (int)System.Math.Min(1000000000L, foe.MyStats.CurrentMaxHP * 10L);
                    if (i % 2 == 0) foe.MagicDamageMe(amount, true, GameData.DamageType.Magic, caster, 0f, 0); else foe.DamageMe(amount, true, GameData.DamageType.Physical, caster, false, false, 0);
                    yield return null;
                }
                yield return null;
                if (foe != null && foe.Alive) log($"  could not kill {foe.MyStats.MyName}: {foe.MyStats.CurrentHP} health");
            }
            // Light blows until one is not resisted.
            IEnumerable<object> Engage(Character foe)
            {
                // Its own movement can undo a jump: repeat it until the character is there.
                for (int i = 0; i < 20 && foe != null && Vector3.Distance(foe.transform.position, caster.transform.position) > 25f; i++)
                {
                    if (NavMesh.SamplePosition(foe.transform.position, out var beside, 8f, NavMesh.AllAreas)) caster.transform.position = beside.position + .2f * Vector3.up;
                    Physics.SyncTransforms();
                    yield return null;
                }
                for (int i = 0; i < 40 && foe != null && foe.Alive && foe.MyNPC?.AggroTable?.Any(slot => slot != null && slot.Player == caster) != true; i++)
                {
                    foe.DamageMe(Mathf.Max(5, foe.MyStats.CurrentMaxHP / 50), true, GameData.DamageType.Physical, caster, false, false, 0);
                    yield return null;
                }
            }
            // The test cannot die, so whatever is still after it has to fall before it is out of combat.
            IEnumerable<object> Calm()
            {
                float end = Time.realtimeSinceStartup + 40f;
                while (GameData.InCombat && !SecretBosses.Called && Time.realtimeSinceStartup < end)
                {
                    foreach (var npc in Alive().Where(npc => npc.CurrentAggroTarget != null).ToArray())
                        foreach (var step in Slay(npc.GetComponent<Character>())) yield return step;
                    yield return new WaitForSecondsRealtime(.5f);
                }
            }
            SecretBosses.Reset();
            log($"Secret boss: {secret.Full} ({secret.Call}): {SecretBosses.Explain(secret.Call)}");
            yield return new WaitForSecondsRealtime(.5f);
            int before = ZoneJournal.Of(scene).Enemies, slain = 0;
            var common = Alive().Where(npc => !DungeonClear.Boss(npc, scene)).OrderBy(npc => Vector3.Distance(npc.transform.position, start)).Select(npc => npc.GetComponent<Character>()).ToArray();
            switch (secret.Call)
            {
                case SecretBosses.Call.Champions:
                    foreach (var foe in common.Take(SecretBosses.ChampionsNeeded))
                    {
                        Check(!Wanted(), "not called too early");
                        Champions.Promote(foe, Champions.Trait.Frenzied);
                        foreach (var step in Slay(foe)) yield return step;
                        slain++;
                    }
                    Check(ZoneJournal.Of(scene).Champions == slain, $"champions are counted ({ZoneJournal.Of(scene).Champions})");
                    break;
                case SecretBosses.Call.Bosses:
                    // Some bosses only appear when others fall.
                    for (int round = 0; round < 8 && !Wanted(); round++)
                    {
                        foreach (var foe in Alive().Where(npc => DungeonClear.Boss(npc, scene)).Select(npc => npc.GetComponent<Character>()).ToArray())
                        {
                            if (foe == null || !foe.Alive) continue;
                            string who = foe.MyStats.MyName;
                            int counted = ZoneJournal.Of(scene).Enemies;
                            foreach (var step in Slay(foe)) yield return step;
                            if (foe != null && foe.Alive) continue;
                            slain++;
                            log($"  slew {who}{(ZoneJournal.Of(scene).Enemies == counted ? ", not counted, " + (foe == null ? "gone without a corpse" : $"{Vector3.Distance(foe.transform.position, caster.transform.position):0} m away, combatant {DungeonClear.Combatant(foe.MyNPC)}, by {foe.LastHitBy?.name}, from the player {HarmonyLib.AccessTools.Field(typeof(Character), "DmgFromPlayerSource").GetValue(foe)}, fighting {string.Join("/", foe.MyNPC.AggroTable.Select(slot => slot?.Player?.name))}") : "")}");
                        }
                        yield return new WaitForSecondsRealtime(1f);
                    }
                    Check(ZoneJournal.Of(scene).Named.Count > 0, $"bosses are ticked off ({string.Join(", ", ZoneJournal.Of(scene).Named)})");
                    break;
                case SecretBosses.Call.Vow:
                    RaidVows.MeetForTest();
                    Check(RaidVows.Swear(RaidVows.Vow.Glory), "a vow is sworn");
                    var god = Alive().Select(npc => npc.GetComponent<Character>()).FirstOrDefault(foe => DungeonClear.BossName(foe.MyNPC) == RaidVows.LastBoss(scene));
                    log($"  {RaidVows.LastBoss(scene)} {(god == null ? "is not here" : "is here")}");
                    if (god != null) { foreach (var step in Slay(god)) yield return step; slain++; }
                    else SecretBosses.VowsKept();
                    break;
                case SecretBosses.Call.Massacre:
                case SecretBosses.Call.Night:
                    if (secret.Call == SecretBosses.Call.Night) GameData.Time.hour = 22;
                    int quota = secret.Call == SecretBosses.Call.Night ? SecretBosses.NightKills : SecretBosses.MassacreKills;
                    foreach (var foe in common)
                    {
                        if (slain >= quota) break;
                        // One off the walkable ground is out of the test's reach.
                        if (foe == null || !foe.Alive || !NavMesh.SamplePosition(foe.transform.position, out _, 8f, NavMesh.AllAreas)) continue;
                        if (Wanted()) { Check(false, $"called too early, after {slain}"); break; }
                        string who = foe.MyStats.MyName;
                        int counted = ZoneJournal.Of(scene).Enemies;
                        bool known = false;
                        foreach (var step in Engage(foe)) yield return step;
                        known = foe != null && foe.Alive && foe.MyNPC.AggroTable.Any(slot => slot != null && slot.Player == caster);
                        foreach (var step in Slay(foe)) yield return step;
                        if (foe != null && foe.Alive) continue;
                        slain++;
                        if (ZoneJournal.Of(scene).Enemies == counted) log($"  kill {slain}, {who}, not counted; fighting the player: {known}, " + (foe == null ? "gone without a corpse"
                            : $"{Vector3.Distance(foe.transform.position, caster.transform.position):0} m away, combatant {DungeonClear.Combatant(foe.MyNPC)}, spawned by an enemy {foe.Master != null}, faction {foe.MyFaction}, last hit by {foe.LastHitBy?.name}, {foe.MyStats.CurrentHP} health"));
                    }
                    break;
                default:
                    var kind = secret.Call == SecretBosses.Call.Ritual ? ZoneEvents.Kind.Ritual : ZoneEvents.Kind.Warlord;
                    bool began = false;
                    for (int i = 0; i < 6 && !began; i++) { began = ZoneEvents.Start(kind); yield return null; }
                    Check(began, $"a {kind} starts");
                    yield return new WaitForSecondsRealtime(1f);
                    foreach (var foe in ZoneEvents.Enemies.ToArray()) { foreach (var step in Slay(foe)) yield return step; slain++; }
                    yield return new WaitForSecondsRealtime(.5f);
                    if (ZoneJournal.Of(scene).NeedEvents > 0) Check(ZoneJournal.Of(scene).Events == 1, "the zone event is counted");
                    break;
            }
            Check(Wanted(), $"the condition calls it (after {slain} kills)");
            Check(ZoneJournal.Of(scene).Enemies >= before + slain, $"kills are counted ({ZoneJournal.Of(scene).Enemies - before} of {slain})");
            if (!Wanted()) SecretBosses.CallNow(false);

            for (int visit = 0; visit < 2; visit++)
            {
                string which = visit == 0 ? "called" : "made new";
                if (NavMesh.SamplePosition(start, out var home2, 8f, NavMesh.AllAreas)) caster.transform.position = home2.position + .2f * Vector3.up;
                foreach (var step in Calm()) yield return step;
                if (visit == 1) SecretBosses.CallNow(true);
                if (!SecretBosses.Called && NavMesh.SamplePosition(start, out home2, 8f, NavMesh.AllAreas)) caster.transform.position = home2.position + .2f * Vector3.up;
                until = Time.realtimeSinceStartup + 40f;
                Character boss = null;
                while (Time.realtimeSinceStartup < until && boss == null)
                {
                    // It waits for the end of any other fight, as a player would have to finish it.
                    foreach (var step in Calm()) yield return step;
                    yield return new WaitForSecondsRealtime(.25f);
                    boss = UnityEngine.Object.FindObjectsOfType<Character>().FirstOrDefault(foe => Champions.IsSecret(foe) && foe.Alive);
                }
                Check(boss != null, $"{which}: it appears (in combat {GameData.InCombat})");
                if (boss == null) continue;
                float distance = Vector3.Distance(boss.transform.position, caster.transform.position);
                log($"  {which}: a {DungeonClear.BossName(boss.MyNPC)}, level {boss.MyStats.Level}, {boss.MyStats.CurrentMaxHP} health, {distance:0} m away, {Champions.Rank(Champions.TraitsOf(boss))}, experience {Champions.NormalExperience(boss)}");
                Check(distance < 45f, $"{which}: close by ({distance:0} m)");
                yield return new WaitForSecondsRealtime(1f);
                Check(boss != null && boss.MyNPC.NamePlateTxt != null && boss.MyNPC.NamePlateTxt.text.Contains(secret.Full), $"{which}: its nameplate shows its name");
                if (NavMesh.SamplePosition(boss.transform.position + 7f * Vector3.back, out var near, 6f, NavMesh.AllAreas)) caster.transform.position = near.position + .2f * Vector3.up;
                caster.transform.LookAt(new Vector3(boss.transform.position.x, caster.transform.position.y, boss.transform.position.z));
                yield return new WaitForSecondsRealtime(1.2f);
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-secret-{visit}.png"));
                yield return new WaitForSecondsRealtime(.5f);
                // A few blows start the fight and its moves.
                bool moves = false;
                var fights = (System.Collections.IDictionary)AccessTools.Field(typeof(TierBossMechanics), "Fights").GetValue(null);
                var banner = AccessTools.Field(typeof(TierBossMechanics), "banner");
                var banners = new HashSet<string>();
                foreach (var step in Engage(boss)) yield return step;
                log($"    leash {AccessTools.Field(typeof(NPC), "LeashRange").GetValue(boss.MyNPC)}, home {Vector3.Distance((Vector3)AccessTools.Field(typeof(NPC), "HomePos").GetValue(boss.MyNPC), boss.transform.position):0} m away");
                until = Time.realtimeSinceStartup + (visit == 0 ? 40f : 15f);
                while (Time.realtimeSinceStartup < until && boss != null && boss.Alive)
                {
                    moves |= fights.Contains(boss);
                    // One that forgot the character is struck again, as a player would.
                    if (!moves && boss.MyNPC.CurrentAggroTarget == null) foreach (var step in Engage(boss)) yield return step;
                    if (visit == 1 && moves) break;
                    if (banner.GetValue(null) is string text && banners.Add(text)) log("    banner: " + text);
                    if (visit == 0 && banners.Count(line => line.Contains(secret.Name) && !line.Contains("has found you")) > 0) break;
                    yield return new WaitForSecondsRealtime(.25f);
                }
                if (boss != null) log($"    target {boss.MyNPC.CurrentAggroTarget?.name}, {boss.MyStats.CurrentHP}/{boss.MyStats.CurrentMaxHP} health, {Vector3.Distance(boss.transform.position, caster.transform.position):0} m away, hostile {boss.AggressiveTowards.Contains(Character.Faction.Player)}, combat {GameData.InCombat}");
                Check(moves, $"{which}: it fights with boss moves");
                var loot = boss.GetComponent<LootTable>();
                int seals = DungeonContracts.Seals;
                if (visit == 1) UnityEngine.Random.InitState(5);
                foreach (var step in Slay(boss)) yield return step;
                yield return new WaitForSecondsRealtime(.6f);
                var drops = loot != null && loot.ActualDrops != null ? loot.ActualDrops.Where(item => item != null).ToArray() : new Item[0];
                log($"  {which}: gold {loot?.MyGold}, drops " + string.Join(", ", drops.Select(item => item.ItemName)));
                if (visit == 0)
                {
                    Check(drops.Any(item => item.Id == DungeonLoot.SecretRelic(scene, tier)?.Id), "the first defeat drops its relic");
                    Check(ZoneJournal.Found(scene), "the journal remembers it");
                    Check(DungeonContracts.Seals == seals + 5, $"the first defeat pays 5 seals ({DungeonContracts.Seals - seals})");
                }
                else Check(DungeonContracts.Seals == seals, "only the first defeat pays seals");
                yield return new WaitForSecondsRealtime(6f);
                Check(!UnityEngine.Object.FindObjectsOfType<Character>().Any(foe => Champions.IsSecret(foe) && foe.Alive), $"{which}: it does not come twice in one visit");
            }

            // The reward, once.
            ZoneJournal.Finish(scene);
            page = ZoneJournal.Of(scene);
            Check(page.Finished && !page.Claimed, $"every goal finished ({page.Done}/{page.Total})");
            foreach (var step in Shot("finished")) yield return step;
            ZoneJournal.Reload();
            page = ZoneJournal.Of(scene);
            Check(page.Finished && page.Secret && page.Known.Count > 0 == page.NeedNamed > 0, "the journal is saved and loaded");
            var inventory = GameData.PlayerInv;
            int gold = inventory.Gold, had = DungeonContracts.Seals;
            bool claimed = ZoneJournal.Claim(area, out string message);
            Check(claimed && inventory.Gold > gold && DungeonContracts.Seals > had, $"the reward: {message}");
            var keepsake = inventory.StoredSlots.Select(slot => slot?.MyItem).FirstOrDefault(item => item != null && item.ItemName.StartsWith("Keepsake of", StringComparison.Ordinal));
            var twin = DungeonLoot.SecretRelic(scene, tier);
            int Sum(Item item) => item.Str + item.End + item.Dex + item.Agi + item.Int + item.Wis + item.Cha;
            Check(keepsake != null && GameData.ItemDB.GetItemByID(keepsake.Id) == keepsake && DungeonLoot.ItemAffixes(keepsake).Count == 5, $"{keepsake?.ItemName}: loads by its saved name and has five affixes");
            if (keepsake != null) log($"  {keepsake.ItemName}: attributes {Sum(keepsake)} against the relic's {Sum(twin)}; {string.Join(", ", DungeonLoot.ItemAffixes(keepsake).Select(entry => $"{entry.Affix.Hook} {entry.Amount}"))}");
            var others = ZoneJournal.Zones("").Select(zone => DungeonLoot.Keepsake(zone.Scene, tier)).ToArray();
            Check(others.All(item => item != null && item.ItemIcon != null) && others.Select(item => item.ItemName).Distinct().Count() == others.Length, $"{others.Length} zones, each with its own keepsake");
            Check(ZoneJournal.Mastered(scene), "the zone is mastered");
            page = ZoneJournal.Of(scene);
            page.Kept = false;
            Check(ZoneJournal.Claim(area, out message) && !ZoneJournal.Claim(area, out _), $"a journal finished before keepsakes gives it once: {message}");
            Check(!ZoneJournal.Claim(area, out _), "only once");
            int next = tier == TierLadder.Highest ? tier - 1 : tier + 1;
            var fresh = ZoneJournal.Of(scene, next);
            Check(fresh.Visited && !fresh.Claimed && fresh.Done == 0 && !fresh.Secret && !ZoneJournal.Claim(area, next, out _), $"{TierLadder.TierName(next)} starts from nothing ({fresh.Done}/{fresh.Total})");
            Check(ZoneJournal.Masteries(scene) == 1 && Mathf.Abs(ZoneJournal.MasteryGold(1) - .5f) < .001f && Mathf.Abs(ZoneJournal.MasteryGold(2) - .55f) < .001f, "a second mastery adds to the first");
            // A journal from before, finished on this tier with the goals of then but not claimed.
            string saved = FusionTestSession.StoragePath(player) + ".zone-journal-v1";
            ZoneJournal.Reload();
            var kept = File.ReadAllLines(saved);
            File.WriteAllLines(saved, kept.Where(line => !line.StartsWith(scene + "|")).Concat(new[] { $"{scene}|1|1|0|0|50|3|2|50|0|3|2|||{tier}|0" + (RaidVows.LastBoss(scene) != null ? "|1|0|3" : "") }));
            ZoneJournal.Reload();
            page = ZoneJournal.Of(scene);
            Check(page.Finished && !page.Claimed && page.NeedEnemies == 50 && ZoneJournal.Of(scene, next).NeedEnemies != 50, "progress from before is kept with the goals it had");
            ZoneJournal.Forget(scene);
            File.WriteAllLines(saved, kept);
            ZoneJournal.LoadForTest();
            Check(ZoneJournal.Of(scene).Claimed && !ZoneJournal.Claim(area, out _), "still only once after loading");
            foreach (var step in Shot("claimed")) yield return step;
        }

        private static bool Wanted() => (bool)AccessTools.Field(typeof(SecretBosses), "wanted").GetValue(null);
    }
}
