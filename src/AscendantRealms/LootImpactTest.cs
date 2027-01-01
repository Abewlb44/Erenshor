using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // impact=1, in a dungeon: how much gear drops, what glows, breaking gear down, trophies and what they change, and the choice in
    // the clear chest.
    internal static class LootImpactTest
    {
        private static string GlowKind(Item item, int quality)
        {
            int prize = DungeonLoot.IsDungeonGear(item) ? DungeonLoot.Prize(item) : 0;
            if (prize >= 9) return "relic";
            if (prize >= 7) return DungeonLoot.BossMark(item) >= 0 ? "boss set" : "signature";
            if (prize >= 5) return "attuned or companion";
            if (prize > 0) return "level gear";
            if (DungeonLoot.IsDungeonGear(item)) return "+" + EquipmentFusion.RankOf(quality);
            if (FusionGameplay.IsKeystoneScroll(item)) return "keystone scroll";
            return FusionGameplay.TryStatScroll(item.Id, out _) ? "stat scroll" : FusionGameplay.TrySpellExperienceScroll(item.Id, out int xp) ? "spell scroll " + xp : item.RequiredSlot == Item.SlotType.General ? item.ItemName : "vanilla gear";
        }

        private static WaitForSecondsRealtime Wait(float seconds) => new WaitForSecondsRealtime(seconds);
        private static void Shot(string home, string name) => ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-impact-{name}.png"));

        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = EnemyCamps.Paused = Nemesis.Paused = WindUps.Paused = true;
            BossBoons.HoldForTest();
            var me = player.Myself;
            var bags = GameData.PlayerInv;
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            void Empty() { foreach (var bag in bags.StoredSlots.Where(one => one != null)) { bag.MyItem = bags.Empty; bag.Quantity = 1; } }
            Empty();
            for (float until = Time.realtimeSinceStartup + 12f; DungeonClear.Size.Bosses + DungeonClear.Size.Trash == 0 && Time.realtimeSinceStartup < until;) yield return Wait(.5f);

            // --- Drops ---
            var roll = AccessTools.Method(typeof(LootTable), "InitLootTable");
            var tables = UnityEngine.Object.FindObjectsOfType<LootTable>().Where(loot => loot.GetComponent<NPC>() is NPC npc && npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc) && DungeonLoot.InLootGroup(loot)).ToArray();
            var run = new float[EquipmentEnchantments.ShardKinds];
            float glowsWere = 0f, glowsNow = 0f;
            var scrolls = AccessTools.Method(typeof(FusionGameplay), "TryDropKeystoneScroll");
            var game = AccessTools.Field(typeof(FusionGameplay), "active").GetValue(null);
            foreach (bool boss in new[] { false, true })
            {
                var shards = new int[EquipmentEnchantments.ShardKinds];
                var were = new Dictionary<string, int>(); var now = new Dictionary<string, int>();
                int kills = 0, glowing = 0, gear = 0, vanilla = 0, most = 0, least = 99, usable = 0, special = 0, glow = 0;
                foreach (var loot in tables.Where(loot => DungeonClear.Boss(loot.GetComponent<NPC>(), scene) == boss))
                    for (int turn = 0; turn < (boss ? 60 : 12); turn++)
                    {
                        loot.ActualDrops.Clear(); loot.ActualDropsQual.Clear();
                        roll.Invoke(loot, null);
                        DungeonLoot.ReplaceRolledGear(loot, tier);
                        var pieces = loot.ActualDrops.Where(DungeonLoot.IsDungeonGear).ToArray();
                        kills++; gear += pieces.Length;
                        vanilla += loot.ActualDrops.Count(DungeonLoot.VanillaGear);
                        for (int i = 0; i < loot.ActualDrops.Count; i++)
                            if (DungeonLoot.IsDungeonGear(loot.ActualDrops[i])) shards[Salvage.KindOf(loot.ActualDrops[i])] += Salvage.Worth(loot.ActualDrops[i], i < loot.ActualDropsQual.Count ? loot.ActualDropsQual[i] : 1).Shards;
                        most = Math.Max(most, pieces.Length); least = Math.Min(least, pieces.Length);
                        usable += pieces.Count(item => DungeonLoot.UsableBy(item, player.CharacterClass));
                        special += pieces.Count(item => DungeonLoot.Prize(item) > 0);
                        // And the scrolls and materials that come with the kill, as when it falls.
                        scrolls.Invoke(game, new object[] { loot, loot.GetComponent<Character>(), me });
                        bool wasLit = false, isLit = false;
                        for (int i = 0; i < loot.ActualDrops.Count; i++)
                        {
                            var item = loot.ActualDrops[i];
                            int quality = loot.ActualDropsQual[i];
                            if (FusionGameplay.GlowRarity(loot, item, quality) == 0) continue;
                            string kind = GlowKind(item, quality);
                            wasLit = true;
                            were[kind] = were.TryGetValue(kind, out int soFar) ? soFar + 1 : 1;
                            if (FusionGameplay.BeamRarity(loot, item, quality) == 0) continue;
                            isLit = true;
                            now[kind] = now.TryGetValue(kind, out soFar) ? soFar + 1 : 1;
                        }
                        if (wasLit) glow++;
                        if (isLit) glowing++;
                    }
                log($"  {(boss ? "bosses" : "others")}: {kills} kills, {gear / (float)Math.Max(1, kills):0.000} mod pieces and {vanilla / (float)Math.Max(1, kills):0.00} of the game's own each, {least} to {most}; {usable} of {gear} usable, {special} special");
                float enemies = boss ? DungeonClear.Size.Bosses : DungeonClear.Size.Trash, share = enemies / Math.Max(1, kills);
                glowsWere += glow * share; glowsNow += glowing * share;
                string Kinds(Dictionary<string, int> of) => string.Join(", ", of.OrderByDescending(one => one.Value).Select(one => $"{one.Key} {one.Value * share:0.00}"));
                log($"    per clear: {glow * share:0.0} worth a colour ({Kinds(were)}); {glowing * share:0.00} glow ({Kinds(now)})");
                if (boss) { log($"  glowing corpses in one full clear: {glowsNow:0.0}, before {glowsWere:0.0}"); Check(glowsNow < (DungeonClear.IsRaid(scene) ? DungeonClear.Size.Bosses + .5f : 2.5f), "only a couple of glows in a clear, and about one for each boss of a raid"); }
                for (int kind = 0; kind < shards.Length; kind++) run[kind] += shards[kind] * share;
                if (boss) log($"  shards if everything of one full clear is broken down, {DungeonClear.Size.Bosses} bosses and {DungeonClear.Size.Trash} others: {string.Join(", ", run.Select((count, kind) => $"{count:0.0} {EquipmentEnchantments.ShardName(kind)}"))}");
                if (kills == 0 || tier == 0) continue;
                if (boss && DungeonClear.IsRaid(scene))
                {
                    Check(least >= 1 && most <= 5 && gear < kills * 3f && vanilla == 0 && usable > gear * .65f, $"a raid boss leaves mostly gear for the class ({usable} of {gear})");
                    // The same for every class of the game.
                    foreach (var who in DungeonLoot.SamplePieces(tier).Where(item => item?.Classes != null).SelectMany(item => item.Classes).Where(one => one != null).Distinct().ToArray())
                    {
                        int of = 0, suits = 0, was = 0;
                        var kinds = new Dictionary<Item.SlotType, int>();
                        foreach (var loot in tables.Where(loot => DungeonClear.Boss(loot.GetComponent<NPC>(), scene)))
                            for (int turn = 0; turn < 15; turn++)
                            {
                                loot.ActualDrops.Clear(); loot.ActualDropsQual.Clear();
                                roll.Invoke(loot, null);
                                DungeonLoot.ReplaceRolledGear(loot, tier);
                                was += loot.ActualDrops.Count(item => DungeonLoot.IsDungeonGear(item) && DungeonLoot.UsableBy(item, who));
                                DungeonLoot.SuitRaidGear(loot, tier, who);
                                foreach (var item in loot.ActualDrops.Where(DungeonLoot.IsDungeonGear))
                                {
                                    of++;
                                    if (!DungeonLoot.UsableBy(item, who)) continue;
                                    suits++;
                                    kinds[item.RequiredSlot] = kinds.TryGetValue(item.RequiredSlot, out int worn) ? worn + 1 : 1;
                                }
                            }
                        log($"    {who.DisplayName}: {suits} of {of} usable, {was} of them before; " + string.Join(", ", kinds.OrderByDescending(one => one.Value).Select(one => $"{one.Key} {one.Value}")));
                        Check(suits > of * .6f && kinds.Count >= 6, $"{who.DisplayName} finds gear for many slots");
                        yield return null;
                    }
                }
                else if (boss) Check(least >= 1 && most <= 4 && gear < kills * 2.2f && vanilla == 0 && usable > gear * .55f, "a boss leaves one or two pieces, mostly for the class");
                else Check(gear < kills * .12f && most <= 1 && vanilla == 0, "others seldom leave gear");
                yield return null;
            }

            Empty();

            // --- What glows ---
            if (tier > 0)
            {
                var plain = DungeonLoot.SamplePieces(tier).Take(200).ToArray();
                Check(plain.All(item => FusionGameplay.LootBeamRarity(item, 1) > 0) && plain.Count(item => FusionGameplay.GlowRarity(null, item, 1) == 0) > 150, $"ordinary Tier {tier} pieces keep their colour but do not glow");
                Check(plain.All(item => FusionGameplay.BeamRarity(null, item, EquipmentFusion.StandardQuality(5)) >= 5), "a +5 piece glows");
                Check(plain.All(item => FusionGameplay.BeamRarity(null, item, EquipmentFusion.StandardQuality(2)) == 0 || DungeonLoot.Prize(item) >= 7), "a +2 piece does not, unless it is one of a kind");
            }

            // --- Trophies ---
            var bosses = TierBossMechanics.Bosses(scene).ToArray();
            log($"  bosses here: {string.Join(", ", bosses)}");
            var all = DungeonLoot.ContractBosses().Where(one => DungeonClear.IsDungeon(one.Scene)).Select(one => (one.Scene, one.Boss)).Concat(bosses.Select(boss => (scene, boss))).Distinct().ToArray();
            int odd = 0;
            foreach (var (place, boss) in all)
                foreach (int at in new[] { 0, 1, 5, 10 })
                {
                    var item = DungeonLoot.Trophy(place, boss, at);
                    bool right = item != null && GameData.ItemDB.GetItemByID(item.Id) == item && !item.ItemName.Any(char.IsDigit) && DungeonLoot.IsTrophy(item, out string s, out string b, out int t) && s == place && b == boss && t == at
                        && DungeonLoot.IsDungeonGear(item) && EquipmentFusion.CanFuse(item) && EquipmentEnchantments.Eligible(item) && DungeonLoot.Prize(item) == 11 && DungeonLoot.UsableBy(item, player.CharacterClass) && RaidSets.Describe(item).Contains("Only one trophy");
                    if (!right) { odd++; if (odd < 5) log($"  odd: {place} {boss} T{at} {item?.ItemName}"); }
                }
            Check(all.Length > 0 && odd == 0, $"{all.Length} trophies at four tiers are sound ({odd} odd)");
            log("  " + string.Join("; ", all.Take(14).Select(one => $"{DungeonLoot.Trophy(one.Item1, one.Item2, 1).ItemName}")));
            log("  powers used: " + string.Join(", ", all.GroupBy(one => BossTrophies.PowerOf(one.Item1, one.Item2)).Select(group => $"{group.Key} {group.Count()}")));
            foreach (BossTrophies.Power power in Enum.GetValues(typeof(BossTrophies.Power))) log($"  {BossTrophies.NameOf(power)}: {BossTrophies.Text(power)}");
            string hero = bosses.Length > 0 ? bosses[0] : all[0].Item2, home2 = bosses.Length > 0 ? scene : all[0].Item1;
            var trophy = DungeonLoot.Trophy(home2, hero, tier);
            int Sum(Item item) => item.Str + item.End + item.Dex + item.Agi + item.Int + item.Wis + item.Cha;
            if (tier > 0)
            {
                var rivals = new[] { DungeonLoot.PieceKind.Trash, DungeonLoot.PieceKind.Boss, DungeonLoot.PieceKind.Attuned }.Select(kind => DungeonLoot.ContractPiece(home2, trophy.RequiredSlot, tier, player.CharacterClass, 3, kind)).Where(item => item != null).ToArray();
                // Each against a boss piece of its own dungeon and slot: dungeons differ in strength.
                var ratios = new List<float>();
                for (int at = 1; at <= 10; at++)
                {
                    var here = new List<(float Ratio, string Name)>();
                    foreach (var (place, boss) in all)
                    {
                        var item = DungeonLoot.Trophy(place, boss, at);
                        var same = Enumerable.Range(0, 5).Select(seed => DungeonLoot.ContractPiece(place, item.RequiredSlot, at, null, seed, DungeonLoot.PieceKind.Boss)).Where(one => one != null && Sum(one) > 0).ToArray();
                        if (same.Length > 0) here.Add((Sum(item) / (float)same.Average(Sum), item.ItemName));
                    }
                    if (here.Count == 0) continue;
                    ratios.AddRange(here.Select(one => one.Ratio));
                    log($"  Tier {at}: {here.Count} trophies have {here.Min(one => one.Ratio):0.00} to {here.Max(one => one.Ratio):0.00} times the attributes of a boss piece, {here.Average(one => one.Ratio):0.00} on average; most: {here.OrderByDescending(one => one.Ratio).First().Name}");
                    yield return null;
                }
                Check(ratios.Count > 0 && ratios.Max() <= 1.3f && ratios.Average() > .85f, $"on every tier trophies are in line with their dungeon's boss pieces ({(ratios.Count == 0 ? 0f : ratios.Max()):0.00} at most)");
                var (names, doubled) = DungeonLoot.DoubledNamesForTest();
                Check(names > 1000 && doubled.Length == 0, $"{names} piece names, {doubled.Length} with a doubled word: {string.Join(", ", doubled.Take(6))}");
                if (rivals.Length > 0) Check(Sum(trophy) <= rivals.Max(Sum) * 1.25f, $"a trophy has no more attributes than other pieces ({Sum(trophy)} to {rivals.Max(Sum)})");
                log($"  {trophy.ItemName}: {trophy.RequiredSlot}, {trophy.HP} health, {trophy.AC} armor, {Sum(trophy)} attributes; an ordinary, a boss and an attuned piece: {string.Join(" / ", rivals.Select(item => $"{item.HP}, {item.AC}, {Sum(item)}"))}");
            }
            BossTrophies.ForgetForTest();
            float first = BossTrophies.ChanceOf(home2, hero, tier);
            for (int i = 0; i < 10; i++) BossTrophies.Roll(home2, hero, tier, 1f);
            float later = BossTrophies.ChanceOf(home2, hero, tier);
            Check(Mathf.Abs(later - first - .025f) < .0001f, $"the chance grows without one ({first:P1} to {later:P1})");
            BossTrophies.Reload();
            Check(BossTrophies.ChanceOf(home2, hero, tier) == later, "and is saved");
            var got = BossTrophies.Roll(home2, hero, tier, 0f);
            BossTrophies.Reload();
            Check(got == trophy && BossTrophies.Found(home2, hero) == tier && BossTrophies.ChanceOf(home2, hero, tier) < first, "a find is remembered, and another is rarer");
            Check(BossTrophies.ChanceOf(home2, hero, Math.Min(10, tier + 1)) >= first || tier == 10, "but not on a higher tier");
            log("  " + BossTrophies.Journal(home2, hero, tier).Trim());
            int found = 0;
            for (int turn = 0; turn < 300; turn++)
            {
                BossTrophies.ForgetForTest();
                for (int kill = 0; kill < 20; kill++) if (BossTrophies.Roll(home2, hero, tier, UnityEngine.Random.value) != null) { found++; break; }
            }
            log($"  found within 20 kills of one boss: {found / 3f:0}%");
            BossTrophies.ForgetForTest();
            BossTrophies.Roll(home2, hero, tier, 0f);
            plugin.ShowBossJournalForTest(TravelZones.Find(home2), tier);
            yield return Wait(1.2f);
            Shot(home, "journal");
            yield return Wait(.6f);
            plugin.ShowBossJournalForTest(null, tier);

            // Worn, in its own slot; and no second one.
            var place1 = bags.EquipmentSlots.First(slot => slot != null && !slot.CosmeticOnly && slot.ThisSlotType == trophy.RequiredSlot);
            var (had, count) = (place1.MyItem, place1.Quantity);
            Check(RaidSets.Trophy == null, "no trophy is worn");
            place1.MyItem = trophy; place1.Quantity = 1; bags.UpdatePlayerInventory(); player.CalcStats();
            yield return null;
            Check(RaidSets.Trophy == BossTrophies.PowerOf(home2, hero) && BossTrophies.Has(BossTrophies.PowerOf(home2, hero)), $"worn, {trophy.ItemName} works");
            var info = GameData.ItemInfoWindow;
            info.DisplayItem(trophy, new Vector2(Screen.width * .45f, Screen.height * .85f), 1, bags);
            yield return Wait(.5f);
            Shot(home, "trophy");
            yield return Wait(.6f);
            info.CloseItemWindow();
            place1.MyItem = had; place1.Quantity = count; bags.UpdatePlayerInventory(); player.CalcStats();

            // --- What each trophy changes ---
            var folk = ClassCombos.Mine;
            Check(folk != ClassCombos.Folk.None, $"a class with combos ({folk})");
            var foe = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, scene)).Select(npc => npc.GetComponent<Character>())
                .Where(one => one.Alive && one.MyStats != null && one.MyStats.CurrentHP > 0).OrderByDescending(one => one.MyStats.CurrentMaxHP).First();
            me.transform.position = foe.transform.position + 2f * Vector3.back;
            Physics.SyncTransforms();
            GameData.PlayerControl.CurrentTarget = foe;
            var combos = ClassCombos.Of(folk);
            int attack = Array.FindIndex(combos, one => one.Attack), free = Array.FindIndex(combos, one => one.Free), mend = Array.FindIndex(combos, one => !one.Attack && !one.Free);
            string blows = "";
            string State(Character one) => $"{one.MyStats.CurrentHP}/{one.MyStats.CurrentMaxHP} health, ward {one.MyStats.SpellShield}, armor {one.MyStats.CurrentAC}, alive {one.Alive}, invulnerable {one.Invulnerable}, faction {one.MyFaction}, curses {EnemyCurses.On(one)}, share {LevelSync.ShareOf(one):0.00}, effects {string.Join(", ", one.MyStats.StatusEffects.Where(effect => effect?.Effect != null).Select(effect => effect.Effect.SpellName))}";
            int ward = 0, dealt = 0, before = 0, health = 0, struck = 0;
            IEnumerable<object> Do(BossTrophies.Power? power, int which)
            {
                BossTrophies.WornForTest = power;
                ClassCombos.ForgetForTest();
                dealt = 0;
                blows = "";
                for (int i = 0; i < 3; i++)
                {
                    foe.Invulnerable = false;
                    // Some enemies carry a ward that takes hits first, and on Heroic Tiers enemies dodge or parry about three in ten: a combo repeats only the health that was lost.
                    ward = Math.Max(ward, foe.MyStats.SpellShield);
                    foe.MyStats.SpellShield = 0;
                    foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
                    player.CurrentHP = player.CurrentMaxHP;
                    foe.MyNPC.ForceAggroOn(me);
                    GameData.InCombat = true;
                    ClassCombos.Use(combos[which].Steps[i], foe);
                    int was = foe.MyStats.CurrentHP, blow = Math.Max(20, foe.MyStats.CurrentMaxHP / 20);
                    int result = 0;
                    for (int tries = 0; tries < 30 && result <= 0; tries++) result = foe.DamageMe(blow, true, GameData.DamageType.Physical, me, false, false, blow);
                    blows += $" [{blow} gave {result}, {was} to {foe.MyStats.CurrentHP}]";
                    dealt += was - foe.MyStats.CurrentHP;
                    if (i < 2) yield return new WaitForSeconds(.45f);
                }
                before = foe.MyStats.CurrentHP;
                health = player.CurrentHP = player.CurrentMaxHP / 2;
                ClassCombos.StruckForTest = 0;
                for (float until = Time.realtimeSinceStartup + 4f; ClassCombos.Landed == null && Time.realtimeSinceStartup < until;) yield return null;
                struck = ClassCombos.StruckForTest;
            }
            foreach (var step in Do(null, attack)) yield return step;
            float usual = ClassCombos.LastDamage / (float)Math.Max(1, dealt), rest = ClassCombos.ReadyInForTest(attack);
            Check(Mathf.Abs(usual - ClassCombos.Share) < .03f && rest > 9f, $"without a trophy the attack combo repeats {usual:P0} and rests {rest:0.0} s ({foe.MyStats.MyName}: {dealt} dealt, {ClassCombos.LastDamage} repeated;{blows}; {State(foe)}; attack {player.AttackAbility}, me alive {me.Alive})");
            if (ward > 0) log($"  {foe.MyStats.MyName} had a ward of {ward}; a blow here is {Math.Max(20, foe.MyStats.CurrentMaxHP / 20)}");
            foreach (var (power, share) in new[] { (BossTrophies.Power.BreakingWave, BossTrophies.WaveShare), (BossTrophies.Power.SinglePoint, BossTrophies.PointShare), (BossTrophies.Power.RedFeast, BossTrophies.FeastShare) })
            {
                foreach (var step in Do(power, attack)) yield return step;
                float now = ClassCombos.LastDamage / (float)Math.Max(1, dealt);
                Check(Mathf.Abs(now - share) < .03f && (power != BossTrophies.Power.SinglePoint || struck == 1), $"{BossTrophies.NameOf(power)}: {now:P0} to {struck}, health +{(player.CurrentHP - health) / (float)player.CurrentMaxHP:P0}");
            }
            foreach (var step in Do(BossTrophies.Power.SecondEcho, attack)) yield return step;
            float echoRest = ClassCombos.ReadyInForTest(attack);
            int afterFirst = foe.MyStats.CurrentHP;
            foe.MyStats.CurrentHP = afterFirst = foe.MyStats.CurrentMaxHP;
            for (float until = Time.realtimeSinceStartup + 5f; foe.Alive && foe.MyStats.CurrentHP >= afterFirst && Time.realtimeSinceStartup < until;) yield return null;
            Check(foe.MyStats.CurrentHP < afterFirst && echoRest > rest + 4f, $"Second Echo strikes again for {afterFirst - foe.MyStats.CurrentHP} after {ClassCombos.LastDamage}, and rests {echoRest:0.0} s");
            foreach (var step in Do(BossTrophies.Power.QuickReturn, attack)) yield return step;
            Check(ClassCombos.ReadyInForTest(attack) < rest - 2f, $"Quick Return rests {ClassCombos.ReadyInForTest(attack):0.0} s");
            BossTrophies.WornForTest = BossTrophies.Power.HarvestMoon;
            float waits = ClassCombos.ReadyInForTest(attack);
            foe.LastHitBy = me;
            ClassCombos.ObserveKill(foe);
            Check(Mathf.Abs(waits - ClassCombos.ReadyInForTest(attack) - BossTrophies.MoonSooner) < .1f, "Harvest Moon: a kill hastens the combos");
            BossTrophies.WornForTest = BossTrophies.Power.LastBreath;
            player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 5);
            yield return null; yield return null;
            Check(ClassCombos.ReadyInForTest(attack) <= 0f, "Last Breath: near death every combo is ready");
            foreach (var step in Do(BossTrophies.Power.UnbrokenVow, mend)) yield return step;
            Check(ClassCombos.Landed == combos[mend].Name && player.CurrentHP <= health + player.CurrentMaxHP * .07f, $"Unbroken Vow: {combos[mend].Name} does not heal ({health} to {player.CurrentHP})");
            foreach (var step in Do(BossTrophies.Power.RollingThunder, attack)) yield return step;
            log($"  Rolling Thunder: after {combos[attack].Name}: {string.Join(", ", ClassCombos.Next(folk))}");
            foreach (var step in Do(BossTrophies.Power.RollingThunder, mend)) yield return step;
            for (float until = Time.realtimeSinceStartup + 2f; ClassCombos.Next(folk).Count == 0 && Time.realtimeSinceStartup < until;) yield return null;
            Check(ClassCombos.Next(folk).Count > 0, $"Rolling Thunder: the last step of {combos[mend].Name} begins the next ({ClassCombos.Status()})");
            BossTrophies.WornForTest = null;
            ClassCombos.ForgetForTest();
            foreach (bool memory in new[] { false, true })
            {
                BossTrophies.WornForTest = memory ? BossTrophies.Power.LongMemory : (BossTrophies.Power?)null;
                ClassCombos.ForgetForTest();
                foe.MyNPC.ForceAggroOn(me);
                ClassCombos.Use(combos[attack].Steps[0], foe);
                for (float until = Time.time + ClassCombos.Between + 1f; Time.time < until;) { player.CurrentHP = player.CurrentMaxHP; yield return null; }
                Check(ClassCombos.Next(folk).Count > 0 == memory, memory ? "Long Memory keeps a combo waiting" : "a combo runs out without it");
            }
            foreach (var step in Do(BossTrophies.Power.LingeringGift, free)) yield return step;
            for (float until = Time.time + ClassCombos.FreeFor + 1f; Time.time < until;) { player.CurrentHP = player.CurrentMaxHP; yield return null; }
            var (one1, two) = FusionGameplay.ComboFreeForTest();
            Check(folk == ClassCombos.Folk.Paladin ? one1 == 5 : folk == ClassCombos.Folk.Reaver ? one1 == 8 : one1 == 40, $"Lingering Gift: the free attack still waits after {ClassCombos.FreeFor + 1f:0} s ({one1}, {two})");
            BossTrophies.WornForTest = null;
            ClassCombos.ForgetForTest();

            // --- Breaking down ---
            Empty();
            var free1 = bags.StoredSlots.Where(slot => slot != null && !slot.TrashSlot).ToArray();
            var ordinary = (tier > 0 ? DungeonLoot.SamplePieces(tier).Where(item => DungeonLoot.Prize(item) == 0) : DungeonLoot.AllLevelPieces(scene)).Where(EquipmentFusion.CanFuse).Take(6).ToArray();
            for (int i = 0; i < ordinary.Length; i++) { free1[i].MyItem = ordinary[i]; free1[i].Quantity = 1; free1[i].UpdateSlotImage(); }
            free1[ordinary.Length].MyItem = trophy; free1[ordinary.Length].Quantity = 1; free1[ordinary.Length].UpdateSlotImage();
            var own = GameData.ItemDB.ItemDB.First(item => DungeonLoot.VanillaGear(item) && EquipmentFusion.CanFuse(item));
            free1[ordinary.Length + 1].MyItem = own; free1[ordinary.Length + 1].Quantity = 1; free1[ordinary.Length + 1].UpdateSlotImage();
            var listed = Salvage.Candidates(bags).ToArray();
            Check(listed.Length == ordinary.Length + 1 && !listed.Any(slot => slot.MyItem == own), $"{listed.Length} pieces can be broken down, the game's own cannot");
            var easy = listed.Where(Salvage.Ordinary).Select(slot => (slot, slot.MyItem, slot.Quantity)).ToArray();
            Check(easy.All(one => one.MyItem != trophy) && (tier == 0 || easy.Length == ordinary.Length), $"all ordinary pieces: {easy.Length}, never the trophy");
            foreach (int page in new[] { 4, 2 })
            {
                plugin.ShowFusionPageForTest(page);
                yield return Wait(1f);
                Shot(home, page == 4 ? "breakdown" : "fusion");
                yield return Wait(.6f);
                plugin.ShowFusionPageForTest(-1);
            }
            var chosen = listed.Where(slot => slot.MyItem != trophy).Select(slot => (slot, slot.MyItem, slot.Quantity)).ToArray();
            var expected = Salvage.ByKind(chosen.Select(one => (one.MyItem, one.Quantity)));
            bool done = Salvage.Break(bags, chosen, out string message);
            bool Exact() => Enumerable.Range(0, EquipmentEnchantments.ShardKinds).All(kind => Salvage.Owned(bags, kind) == expected.Where(one => one.Kind == kind).Sum(one => one.Count));
            Check(done && Exact() && Salvage.Candidates(bags).Count() == 1, message);
            Check(!Salvage.Break(bags, chosen, out _) && Exact(), "the same pieces cannot be broken down twice");
            Check(tier == 0 ? expected.All(one => one.Kind == 0) : expected.All(one => one.Kind == RareLootBeam.GradeOf(tier) || one.Kind == RareLootBeam.GradeOf(tier + 1)), $"Tier {tier} gear gives {Salvage.Text(expected)}");
            GameData.InCombat = false;
            var kept = Salvage.Candidates(bags).First();
            log("  shards to each rank: " + string.Join(", ", Enumerable.Range(0, 10).Select(rank => Salvage.Cost(trophy, EquipmentFusion.StandardQuality(rank)))));
            var costs = Enumerable.Range(0, 10).Select(rank => Salvage.Cost(trophy, EquipmentFusion.StandardQuality(rank))).ToArray();
            Check(costs.Skip(3).Select((cost1, i) => cost1 / (float)costs[i + 2]).All(step => step > 1.65f && step < 1.9f), $"every rank costs about 1.8 times the last, {costs.Sum()} in all");
            Check(Enumerable.Range(1, 10).All(rank => Salvage.Worth(trophy, EquipmentFusion.StandardQuality(rank)).Shards < costs.Take(rank).Sum() + Salvage.Worth(trophy, 1).Shards), "breaking down never gives back more than fusing took");
            Check(Salvage.KindOf(trophy) == (tier == 0 ? 0 : RareLootBeam.GradeOf(tier + 1)) && (tier == 0 || run[Salvage.KindOf(trophy)] > 5f), $"a trophy takes {EquipmentEnchantments.ShardName(Salvage.KindOf(trophy))} shards, which drop here");
            // Only its own kind works, and the old shards on anything.
            void ClearShards() { foreach (var bag in bags.StoredSlots.Where(one => one?.MyItem != null && EquipmentEnchantments.IsMaterial(one.MyItem.Id))) { bag.MyItem = bags.Empty; bag.Quantity = 1; bag.UpdateSlotImage(); } }
            int own1 = Salvage.KindOf(kept.MyItem), cost = Salvage.Cost(kept.MyItem, kept.Quantity);
            ClearShards();
            Salvage.Gain(bags, Enumerable.Range(0, EquipmentEnchantments.ShardKinds).Where(kind => kind != own1).Select(kind => (kind, 500)), 0);
            Check(!Salvage.Upgrade(bags, kept, out message) && kept.Quantity == 1 && Salvage.Owned(bags, own1 == 0 ? 1 : 0) == 500, "500 of every other kind: " + message);
            Salvage.Gain(bags, new[] { (own1, cost - 1) }, 0);
            Check(!Salvage.Upgrade(bags, kept, out message) && kept.Quantity == 1, "one too few: " + message);
            Salvage.Gain(bags, new[] { (own1, 1) }, 0);
            plugin.ShowFusionPageForTest(2);
            yield return Wait(1f);
            Shot(home, "shards");
            Check(FusionPanel.ShardsEndForTest <= 0f, $"all seven kinds fit beside the button ({FusionPanel.ShardsEndForTest:0})");
            yield return Wait(.6f);
            plugin.ShowFusionPageForTest(-1);
            Check(Salvage.Upgrade(bags, kept, out message) && EquipmentFusion.RankOf(kept.Quantity) == 1 && Salvage.Owned(bags, own1) == 0 && Salvage.Owned(bags, own1 == 0 ? 1 : 0) == 500, message);
            ClearShards();
            int next = Salvage.Cost(kept.MyItem, kept.Quantity);
            Salvage.Gain(bags, new[] { (own1, 2) }, 0);
            bags.AddItemToInv(EquipmentEnchantments.Material(EquipmentEnchantments.ShardId), next);
            Check(Salvage.Upgrade(bags, kept, out message) && Salvage.Owned(bags, own1) == 0 && Salvage.Old(bags) == 2, "two of its own, the rest old shards: " + message);
            Check(Enumerable.Range(0, EquipmentEnchantments.ShardKinds).Select(kind => EquipmentEnchantments.Material(EquipmentEnchantments.ShardOf(kind))).All(item => item != null && item.ItemIcon != null && item.Stackable && GameData.ItemDB.GetItemByID(item.Id) == item), "every kind has an item that loads from a save");
            Empty();
            foreach (var step in FusionProgressTest.Steps(plugin, plugin.FusionPanelForTest, home, trophy, log, Check)) yield return step;
            Empty();

            // --- A great find ---
            BossTrophies.ForgetForTest();
            FusionGameplay.LastFindForTest = null;
            Check(DungeonClear.ChoiceGrade(DungeonClear.ChoiceScore(true, 0, false, false)).Rank < DungeonClear.ChoiceGrade(DungeonClear.ChoiceScore(false, 4, true, false)).Rank, "a better clear offers better pieces");

            // --- The chest ---
            int seen = 0, bossKills = 0, trophies = 0;
            for (float until = Time.realtimeSinceStartup + 60f; !DungeonClear.CompletedHere(scene) && Time.realtimeSinceStartup < until;)
            {
                foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) && npc.GetComponent<Character>() is Character one && one.Alive && one.MyStats != null && one.MyStats.CurrentHP > 0).Take(12).ToArray())
                {
                    var one = npc.GetComponent<Character>();
                    bool boss = DungeonClear.Boss(npc, scene);
                    one.Invulnerable = false;
                    one.MyStats.CurrentHP = Math.Min(one.MyStats.CurrentHP, 1);
                    one.MagicDamageMe(100000, true, GameData.DamageType.Magic, me, 0f, 100000);
                    if (one.Alive) one.DamageMe(100000, true, GameData.DamageType.Physical, me, false, false, 100000);
                    if (one.Alive) continue;
                    seen++;
                    if (boss) bossKills++;
                    trophies += one.GetComponent<LootTable>().ActualDrops.Count(item => DungeonLoot.IsTrophy(item, out _, out _, out _));
                }
                player.CurrentHP = player.CurrentMaxHP;
                yield return null;
            }
            Check(DungeonClear.CompletedHere(scene), $"cleared after {seen} kills, {bossKills} bosses, {trophies} trophies");
            if (!DungeonClear.CompletedHere(scene)) yield break;
            yield return Wait(1.5f);
            var chest = DungeonClear.ChestForTest;
            Check(chest.HasValue, "the clear chest stands");
            if (!chest.HasValue) yield break;
            foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>()) if (DungeonClear.Combatant(npc)) npc.CurrentAggroTarget = null;
            bool opened = false;
            for (float until = Time.realtimeSinceStartup + 15f; !opened && Time.realtimeSinceStartup < until;)
            {
                me.transform.position = chest.Value + .8f * Vector3.back;
                Physics.SyncTransforms();
                GameData.InCombat = false;
                opened = DungeonClear.OpenForTest();
                yield return null;
            }
            var offers = DungeonClear.ChoicesForTest;
            log("  offered: " + string.Join(", ", offers.Select(one => $"{one.Item.ItemName} {EquipmentFusion.RankLabel(one.Quality)} ({one.Item.RequiredSlot})")));
            Check(opened && offers.Length == DungeonClear.ChoiceCount && offers.Select(one => one.Item.RequiredSlot).Distinct().Count() == offers.Length && offers.All(one => DungeonLoot.UsableBy(one.Item, player.CharacterClass)),
                $"the chest offers {offers.Length} pieces for the class, each for another slot");
            Check(DungeonClear.RewardGearForTest <= 1, $"besides them no gear but a twist's ({DungeonClear.RewardGearForTest})");
            // Enemies that still remember the character must not close the window.
            IEnumerable<object> Hold(float seconds, bool hover)
            {
                for (float until = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < until;)
                {
                    foreach (var one in UnityEngine.Object.FindObjectsOfType<NPC>()) if (one.CurrentAggroTarget == me) { one.CurrentAggroTarget = null; one.AggroTable?.Clear(); }
                    GameData.AttackingPlayer.Clear();
                    GameData.InCombat = false;
                    me.transform.position = chest.Value + .8f * Vector3.back;
                    DungeonClear.OpenForTest();
                    if (hover) DungeonClear.HoverForTest(0);
                    yield return null;
                }
            }
            foreach (var step in Hold(5f, false)) yield return step;
            Check(DungeonClear.ChooseRoomForTest >= 0f, $"the Choose buttons are inside the window ({DungeonClear.ChooseRoomForTest:0} to spare)");
            Shot(home, "chest");
            foreach (var step in Hold(.6f, false)) yield return step;
            foreach (var step in Hold(.6f, true)) yield return step;
            Shot(home, "chesthover");
            foreach (var step in Hold(.6f, true)) yield return step;
            DungeonClear.HoverForTest(-1);
            if (offers.Length > 1)
            {
                var others = Salvage.ByKind(offers.Where((_, i) => i != 1));
                bool took = false;
                for (float until = Time.realtimeSinceStartup + 8f; !took && Time.realtimeSinceStartup < until;)
                {
                    me.transform.position = chest.Value + .8f * Vector3.back;
                    GameData.InCombat = false;
                    DungeonClear.OpenForTest();
                    took = DungeonClear.ChooseForTest(1);
                    yield return null;
                }
                log($"  the two others give {Salvage.Text(others)}");
                Check(took && DungeonClear.ChoicesForTest.Length == 0 && bags.StoredSlots.Any(slot => slot != null && slot.MyItem == offers[1].Item && slot.Quantity == offers[1].Quality) && others.All(one => Salvage.Owned(bags, one.Kind) == one.Count),
                    $"one is kept, the others give {Salvage.Text(others)}");
                Check(!DungeonClear.ChooseForTest(0), "and that is all");
            }

            // A trophy on a corpse: its banner and glow.
            var last = UnityEngine.Object.FindObjectsOfType<NPC>().Select(npc => npc.GetComponent<Character>()).FirstOrDefault(one => one != null && !one.Alive && one.GetComponent<LootTable>()?.ActualDrops != null && one.gameObject.activeInHierarchy);
            if (last != null)
            {
                var loot = last.GetComponent<LootTable>();
                loot.ActualDrops = new List<Item> { trophy };
                loot.ActualDropsQual = new List<int> { 1 };
                last.LastHitBy = me;
                foreach (var old in UnityEngine.Object.FindObjectsOfType<RareLootBeam>()) UnityEngine.Object.Destroy(old.gameObject);
                yield return null;
                AccessTools.Method(typeof(FusionGameplay), "ShowRareLootBeam").Invoke(null, new object[] { loot, last });
                me.transform.position = last.transform.position + 4f * Vector3.back;
                yield return Wait(1f);
                Check(FusionGameplay.LastFindForTest == trophy && UnityEngine.Object.FindObjectsOfType<RareLootBeam>().Any(one => one.Belongs(loot) && one.Showing == 11), "a trophy glows in the highest colour and is announced");
                Shot(home, "find");
                yield return Wait(.6f);
            }
            else log("  no corpse left to show a find on");
        }
    }
}
