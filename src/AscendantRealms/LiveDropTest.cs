using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Live drop test. Runs only in an isolated test install (ErenTest app.info plus ASCENDANT_REALMS_TEST_PROFILE) and only
    // while "ascendant-live-test.txt" sits in its folder (lines: scene=..., tier=..., class=Paladin). It loads that class's
    // character into the dungeon, sets the Heroic Tier, kills every boss and monster through the game's own damage and
    // death code, checks what each corpse holds, then equips an Empowered weapon, checks its glow and bonuses, takes a
    // screenshot, writes "ascendant-live-test-result.txt" and closes the game.
    internal static class LiveDropTest
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static Character watched;
        private static Item[] watchedLoot;

        internal static IEnumerator Run()
        {
            if (!FusionTestSession.IsIsolatedProfile) yield break;
            string home = Directory.GetParent(Application.dataPath).FullName;
            string config = Path.Combine(home, "ascendant-live-test.txt");
            if (!File.Exists(config)) yield break;
            var settings = File.ReadAllLines(config).Select(line => line.Split(new[] { '=' }, 2)).Where(parts => parts.Length == 2)
                .ToDictionary(parts => parts[0].Trim(), parts => parts[1].Trim(), StringComparer.OrdinalIgnoreCase);
            // Other tests measure in the areas as they are without the hosts of the tiers.
            TierLayout.PacksPausedForTest = !settings.ContainsKey("openworld");
            Patrols.Paused = !settings.TryGetValue("openworld", out var walks) || walks != "patrols";
            BossLinks.Paused = DangerSpells.Paused = true;
            TierWorlds.PausedForTest = !settings.TryGetValue("worlds", out var hosts) || hosts == "3";
            string output = Path.Combine(home, "ascendant-live-test-result.txt");
            File.WriteAllText(output, $"Live drop test · {DateTime.Now:u}{Environment.NewLine}");
            void Log(string line) => File.AppendAllText(output, line + Environment.NewLine);
            Application.runInBackground = true;
            AudioListener.volume = 0f;
            var harmony = new Harmony("ascendant.live-drop-test");
            using (var steps = Steps(settings, home, Log, harmony))
            {
                while (true)
                {
                    bool next;
                    try { next = steps.MoveNext(); }
                    catch (Exception exception) { Log("CRASH " + exception); break; }
                    if (!next) break;
                    yield return steps.Current;
                }
            }
            harmony.UnpatchSelf();
            File.Delete(config);
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit();
        }

        private static IEnumerable<object> ContractSteps(string scene, int tier, string wantedClass, string home, Action<string> log,
            Action<bool, string> check)
        {
            var player = GameData.PlayerStats;
            var inventory = GameData.PlayerInv;
            yield return new WaitForSecondsRealtime(1f);
            var slots = DungeonContracts.RewardSlots;
            log("Reward slots: " + string.Join(", ", slots.Select(DungeonContracts.SlotName)));
            check(slots.Length >= 14, $"at least 14 reward slots ({slots.Length})");
            log("Charms and auras: " + string.Join("; ", GameData.ItemDB.ItemDB.Where(item => item != null
                && (item.RequiredSlot == Item.SlotType.Charm || item.RequiredSlot == Item.SlotType.Aura))
                .Select(item => $"{item.ItemName} [{item.RequiredSlot} L{item.ItemLevel} {(item.Classes == null ? "-" : string.Join("/", item.Classes.Select(cls => cls?.name)))}"
                    + $" gear={DungeonLoot.VanillaGear(item)} stack={item.Stackable} relic={item.Relic} notrade={item.NoTradeNoDestroy}]")));
            foreach (var slot in slots)
            {
                var piece = DungeonContracts.RewardFor(scene, slot, tier, player, 1);
                var plain = DungeonContracts.RewardItem(player, slot, 1);
                bool fits(Item item) => item != null && DungeonLoot.SlotFits(item.RequiredSlot, slot)
                    && (item.Classes == null || item.Classes.Count == 0 || item.Classes.Contains(player.CharacterClass));
                log($"  {DungeonContracts.SlotName(slot)}: {piece?.ItemName ?? "none"}{(DungeonLoot.IsDungeonGear(piece) ? " (tiered)" : piece != null ? " (vanilla)" : "")}"
                    + $" · normal mode: {plain?.ItemName ?? "none"} (level {plain?.ItemLevel})");
                check(fits(piece), $"{slot}: a Heroic reward the class can wear");
                check(fits(plain), $"{slot}: a normal-mode reward the class can wear");
                check(tier == 0 || !DungeonLoot.HasTable(scene) || slot == Item.SlotType.Aura || slot == Item.SlotType.Charm || DungeonLoot.IsDungeonGear(piece),
                    $"{slot}: the Heroic reward is the dungeon's tiered piece");
            }

            // On Heroic Tiers every grade pays a tiered piece in every zone, weapons included.
            if (DungeonContracts.ContractTier > 0)
            {
                int now = DungeonContracts.ContractTier;
                var plainOnes = new List<string>();
                foreach (var area in TravelZones.All.Where(area => area.MinLevel > 0))
                    foreach (DungeonContracts.Grade grade in Enum.GetValues(typeof(DungeonContracts.Grade)))
                        foreach (var slot in new[] { Item.SlotType.Primary, Item.SlotType.Secondary, Item.SlotType.Head })
                        {
                            var paid = DungeonContracts.RewardOf(new DungeonContracts.Contract { Id = 77, Kind = DungeonContracts.Kind.Cull, Grade = grade, Scene = area.Scene, Needed = 1, Slot = slot }, player).Item;
                            if (!DungeonLoot.IsDungeonGear(paid) || DungeonLoot.ItemTier(paid) != now || slot == Item.SlotType.Primary && paid.WeaponDmg <= 0) plainOnes.Add($"{area.Scene} {grade} {slot}: {paid?.ItemName}");
                        }
                check(plainOnes.Count == 0, $"every zone and grade pays tiered pieces, with weapons for the main hand ({plainOnes.Count} not: {string.Join("; ", plainOnes.Take(8))})");
                yield return null;
                var classes = GameData.ItemDB.ItemDB.Where(item => item?.Classes != null).SelectMany(item => item.Classes).Where(cls => cls != null).Distinct().ToArray();
                var unarmed = new List<string>();
                foreach (var cls in classes)
                    foreach (var area in TravelZones.All.Where(area => DungeonLoot.HasTable(area.Scene)))
                        foreach (int t in new[] { 1, 5, 10 })
                            foreach (var kind in new[] { DungeonLoot.PieceKind.Trash, DungeonLoot.PieceKind.Boss })
                                if (!(DungeonLoot.ContractPiece(area.Scene, Item.SlotType.Primary, t, cls, 5, kind) is Item weapon) || weapon.WeaponDmg <= 0) unarmed.Add($"{cls.name} {area.Scene} T{t} {kind}");
                log($"  weapon rewards for {string.Join(", ", classes.Select(cls => cls.name))}");
                check(unarmed.Count == 0, $"every class gets a tiered weapon from every dungeon at Tiers 1, 5 and 10 ({unarmed.Count} not: {string.Join("; ", unarmed.Take(8))})");
            }

            var offers = DungeonContracts.Available.ToArray();
            log("Offers: " + string.Join("; ", offers.Select(offer => $"[{offer.Grade}] {DungeonContracts.Title(offer)}")));
            check(offers.Length >= 4, $"at least 4 offers ({offers.Length})");
            check(offers.All(offer => offer.Scene == scene), "every offer is for this area");
            log("  offered pieces: " + string.Join("; ", offers.Select(offer => { var paid = DungeonContracts.Preview(offer, player); return $"[{offer.Grade}] {DungeonContracts.SlotName(offer.Slot)} {DungeonContracts.RankedName(paid.Item, paid.Quality)}"; })));
            // The slots this area drops something for; an area with fewer than there are offers pays some of them twice.
            var here = slots.Where(slot => slot != Item.SlotType.Aura && slot != Item.SlotType.Charm
                && AreaLoot.Piece(scene, slot, DungeonContracts.ContractTier, player, 1, player.Level, DungeonContracts.Grade.Easy) != null).ToArray();
            log("  slots with drops of this area: " + string.Join(", ", here.Select(DungeonContracts.SlotName)));
            check(here.Length > 0 && offers.Select(offer => offer.Slot).Distinct().Count() == Math.Min(offers.Length, here.Length)
                && (!here.Contains(Item.SlotType.Primary) || offers.Any(offer => offer.Slot == Item.SlotType.Primary)), "the offers pay for as many different slots as the area drops, and a weapon if it has one");
            check(DungeonContracts.ContractTier == 0 || offers.All(offer => DungeonLoot.IsDungeonGear(DungeonContracts.Preview(offer, player).Item)
                && DungeonLoot.ItemTier(DungeonContracts.Preview(offer, player).Item) == DungeonContracts.ContractTier), "every offer shows a piece of this Heroic Tier");
            string lineup = string.Join(", ", offers.Select(offer => offer.Grade));
            check(lineup == string.Join(", ", DungeonContracts.OfferGrades), $"offers run Easy x3, Medium x2, Veteran, Elite, Impossible ({lineup})");
            foreach (var offer in offers) log($"  [{offer.Grade}] {DungeonContracts.Title(offer)}: {DungeonContracts.Describe(offer)}");
            // Rewards climb with the grade, and with the Heroic Tier.
            var byGrade = offers.GroupBy(offer => offer.Grade).Select(group => (Grade: group.Key, Reward: DungeonContracts.RewardOf(group.First(), player))).ToArray();
            foreach (var (g, r) in byGrade)
                log($"  {g} at Tier {r.Tier}: {r.Gold:N0} gold, {r.Experience:N0} xp, {r.Essence} essence, {r.Materials} {r.Material}, {r.Scrolls}x{r.ScrollChance:P0} scroll, {r.Seals} seals");
            check(byGrade.Zip(byGrade.Skip(1), (a, b) => b.Reward.Gold > a.Reward.Gold && b.Reward.Essence >= a.Reward.Essence && b.Reward.Seals >= a.Reward.Seals).All(up => up),
                "gold, essence and seals rise with each grade");
            {
                var probe = offers.Last();
                foreach (var leftover in DungeonContracts.Active.ToArray()) DungeonContracts.Abandon(leftover);
                ((HashSet<long>)AccessTools.Field(typeof(DungeonContracts), "taken").GetValue(null)).Clear();
                check(DungeonContracts.Accept(probe, out string probeMessage), "accepted the Impossible offer: " + probeMessage);
                var held = DungeonContracts.Active.Last();
                held.Tier = 0; var tier0 = DungeonContracts.RewardOf(held, player);
                held.Tier = 5; var tier5 = DungeonContracts.RewardOf(held, player);
                log($"  Impossible at Tier 0: {tier0.Gold:N0} gold, {tier0.Essence} essence, {tier0.Materials} materials, {tier0.Seals} seals; Tier 5: {tier5.Gold:N0}, {tier5.Essence}, {tier5.Materials}, {tier5.Seals}");
                check(tier5.Gold > tier0.Gold && tier5.Essence > tier0.Essence && tier5.Materials > tier0.Materials && tier5.Seals > tier0.Seals,
                    "every reward grows with the Heroic Tier");
                log($"  Tiers: effective {HeroicRewards.ActiveTier}, chosen {HeroicRewards.SelectedTier}, contracts {DungeonContracts.ContractTier}");
                check(!DungeonContracts.CanAccept(probe, out string twice), "a held contract cannot be taken twice: " + twice);
                held.Progress = 1;
                DungeonContracts.Abandon(held);
                AccessTools.Method(typeof(DungeonContracts), "Load").Invoke(null, null);
                check(DungeonContracts.Accept(probe, out string back), "an abandoned contract can be accepted again: " + back);
                held = DungeonContracts.Active.Last();
                check(held.Id == probe.Id && held.Progress == 0 && held.BossKills == 0, "and starts over: " + held.State);
                DungeonContracts.Abandon(held);
            }
            var rolled = Enumerable.Range(0, 60).Select(_ => DungeonContracts.RandomScrollStat()).Distinct().Count();
            check(rolled >= Math.Min(4, FusionGameplay.StatScrollStats), $"stat scrolls roll random stats ({rolled} different in 60 rolls)");

            // Every dungeon has a tiered piece of its own for every slot, whatever the contract's grade.
            if (tier > 0)
            {
                var missing = new List<string>();
                var everyone = GameData.ItemDB.ItemDB.Where(item => item?.Classes != null).SelectMany(item => item.Classes).Where(cls => cls != null).Distinct().ToArray();
                int asked = 0;
                foreach (var area in TravelZones.All.Where(area => DungeonLoot.HasTable(area.Scene)))
                {
                    foreach (var cls in everyone)
                        for (int at = 1; at <= 10; at++)
                            if (cls == player.CharacterClass || at == 5)
                                foreach (var slot in slots.Where(one => one != Item.SlotType.Aura && one != Item.SlotType.Charm))
                                    foreach (var kind in new[] { DungeonLoot.PieceKind.Trash, DungeonLoot.PieceKind.Boss })
                                    {
                                        asked++;
                                        var made = DungeonLoot.ContractPiece(area.Scene, slot, at, cls, 3, kind);
                                        if (made == null || !DungeonLoot.SlotFits(made.RequiredSlot, slot) || DungeonLoot.ItemTier(made) != at
                                            || made.Classes != null && made.Classes.Count > 0 && !made.Classes.Contains(cls)) missing.Add($"{cls.name} {area.Scene} T{at} {slot} {kind}: {made?.ItemName ?? "none"}");
                                    }
                    yield return null;
                }
                check(missing.Count == 0, $"every dungeon has a wearable tiered piece for every slot ({missing.Count} of {asked} not: {string.Join("; ", missing.Take(8))})");
            }

            // Harder contracts pay better items: averaged over the slots, each grade beats the one before.
            float Worth(Item item, int quality) => item == null ? 0 : item.CalcACHPMC(item.HP, quality) + item.CalcACHPMC(item.Mana, quality) + 4 * item.CalcAC(item.AC, quality)
                + 10 * item.CalcDmg(item.WeaponDmg, quality) + 10 * new[] { item.Str, item.End, item.Dex, item.Agi, item.Int, item.Wis, item.Cha }.Sum(value => item.CalcStat(value, quality));
            float last = 0;
            foreach (var grade in new[] { DungeonContracts.Grade.Easy, DungeonContracts.Grade.Medium, DungeonContracts.Grade.Veteran, DungeonContracts.Grade.Elite, DungeonContracts.Grade.Impossible })
            {
                float total = 0; bool wearable = true; var names = new List<string>();
                // Areas drop no charms and auras of their own, so no contract is made for those slots.
                foreach (var slot in slots.Where(one => one != Item.SlotType.Aura && one != Item.SlotType.Charm))
                    for (int seed = 1; seed <= 3; seed++)
                    {
                        var paid = DungeonContracts.RewardOf(new DungeonContracts.Contract { Id = seed * 31, Kind = DungeonContracts.Kind.Cull, Grade = grade, Scene = scene, Needed = 1, Slot = slot }, player);
                        total += Worth(paid.Item, paid.Quality);
                        wearable &= paid.Item != null && (slot == Item.SlotType.Primary ? DungeonLoot.SlotFits(paid.Item.RequiredSlot, slot) && paid.Item.WeaponDmg > 0 : AreaLoot.Piece(scene, slot, DungeonContracts.ContractTier, player, 1, player.Level, grade) != null ? DungeonLoot.SlotFits(paid.Item.RequiredSlot, slot) : here.Any(other => DungeonLoot.SlotFits(paid.Item.RequiredSlot, other)))
                            && (paid.Item.Classes == null || paid.Item.Classes.Count == 0 || paid.Item.Classes.Contains(player.CharacterClass));
                        if (seed == 1) names.Add(DungeonContracts.RankedName(paid.Item, paid.Quality));
                    }
                log($"  {grade} items, average worth {total / slots.Length / 3:0}: {string.Join("; ", names)}");
                check(wearable, $"{grade}: every slot pays an item the class can wear, of that slot where the area drops one");
                check(total > last, $"{grade} items are better than the grade before");
                last = total;
            }
            // Every area's own rewards.
            {
                var areas = TravelZones.All.Where(entry => DungeonClear.IsDungeon(entry.Scene) || DungeonClear.IsOutdoor(entry.Scene)).ToArray();
                foreach (var entry in areas)
                    log($"  {entry.Name}: extra {AreaRewards.ExtraName(entry.Scene)}; {AreaRewards.StatNames(entry.Scene)}; around it {AreaRewards.List(AreaRewards.Around(entry.Scene).Select(DungeonContracts.ZoneName))}; at its level {AreaRewards.DungeonNames(entry.Scene, entry.MaxLevel)}");
                check(areas.All(entry => AreaRewards.Paying(entry.Scene, entry.MaxLevel).Length > 0), "every area has dungeons to pay from");
                check(areas.Where(entry => DungeonLoot.HasTable(entry.Scene)).All(entry => AreaRewards.Around(entry.Scene)[0] == entry.Scene), "a dungeon pays its own gear first");
                check(areas.Select(entry => $"{AreaRewards.ExtraName(entry.Scene)}|{AreaRewards.StatNames(entry.Scene)}|{AreaRewards.DungeonNames(entry.Scene, entry.MaxLevel)}").Distinct().Count() == areas.Length, "no two areas pay the same");
                check(areas.Select(entry => AreaRewards.Place(entry.Scene)).Distinct().Count() == areas.Length, "no two areas share contract numbers");
                var locals = DungeonClear.Locals(SceneManager.GetActiveScene());
                log($"  lives here: {string.Join(", ", locals)}");
                foreach (var one in offers) log($"  [{one.Grade}] {DungeonContracts.Title(one)}: {DungeonContracts.Describe(one)}");
                check(locals.Count == 0 || offers.Any(one => one.Kind == DungeonContracts.Kind.Quarry), "contracts on this area's own creatures");
                if (locals.Count > 0)
                {
                    var held = ((List<DungeonContracts.Contract>)AccessTools.Field(typeof(DungeonContracts), "active").GetValue(null));
                    var quarry = new DungeonContracts.Contract { Id = 78, Kind = DungeonContracts.Kind.Quarry, Grade = DungeonContracts.Grade.Easy, Scene = scene, Target = locals[0], Needed = 2 };
                    held.Add(quarry);
                    var kill = AccessTools.Method(typeof(DungeonContracts), "Kill");
                    kill.Invoke(null, new object[] { scene, locals[0], 1, false });
                    kill.Invoke(null, new object[] { scene, "Somebody else", 99, false });
                    check(quarry.Progress == 1, "only its own creature counts: " + quarry.State);
                    held.Remove(quarry);
                }
            }

            // Boss kills count beside the main goal, and dying starts an Impossible contract over.
            {
                var hard = new DungeonContracts.Contract { Id = 77, Kind = DungeonContracts.Kind.Cull, Grade = DungeonContracts.Grade.Impossible, Scene = scene, Needed = 3, Bosses = 1, Deathless = true };
                ((List<DungeonContracts.Contract>)AccessTools.Field(typeof(DungeonContracts), "active").GetValue(null)).Add(hard);
                var kill = AccessTools.Method(typeof(DungeonContracts), "Kill");
                int count = 0;
                void Slay(bool boss) => kill.Invoke(null, new object[] { scene, "Contract test " + count++, 99, boss });
                Slay(false); Slay(false);
                check(hard.Progress == 2 && hard.BossKills == 0, "two kills: " + hard.State);
                DungeonContracts.PlayerDied(scene);
                check(hard.Progress == 0, "dying starts it over: " + hard.State);
                for (int i = 0; i < 4; i++) Slay(false);
                check(hard.Progress == 3 && !hard.Done, "kills alone do not finish it: " + hard.State);
                Slay(true);
                check(hard.Done, "the boss kill finishes it: " + hard.State);
                DungeonContracts.PlayerDied(scene);
                check(hard.Done, "dying after it is done costs nothing");
                AccessTools.Method(typeof(DungeonContracts), "Load").Invoke(null, null);
                var loaded = DungeonContracts.Active.FirstOrDefault(entry => entry.Id == 77);
                check(loaded != null && loaded.Bosses == 1 && loaded.BossKills == 1 && loaded.Deathless, "boss kills are saved");
                if (loaded != null) DungeonContracts.Abandon(loaded);
            }

            // Room for the rewards.
            foreach (var spare in inventory.StoredSlots.Where(entry => entry != null && !entry.TrashSlot && entry.MyItem != inventory.Empty).Reverse().Take(10))
                spare.MyItem = inventory.Empty;
            inventory.UpdatePlayerInventory();
            int Count(Item item) => item == null ? 0 : inventory.StoredSlots.Where(entry => entry?.MyItem != null && entry.MyItem.Id == item.Id)
                .Sum(entry => entry.MyItem.Stackable ? entry.Quantity : 1);
            var seals = AccessTools.Property(typeof(DungeonContracts), nameof(DungeonContracts.Seals));
            foreach (var abandon in DungeonContracts.Active.ToArray()) DungeonContracts.Abandon(abandon);
            // Earlier runs took this rotation's offers.
            ((HashSet<long>)AccessTools.Field(typeof(DungeonContracts), "taken").GetValue(null)).Clear();

            var offer1 = offers.OrderByDescending(offer => offer.Grade).First();
            check(DungeonContracts.Accept(offer1, out string message), "accepted " + message);
            var contract = DungeonContracts.Active.Last();
            contract.Progress = contract.Needed;
            contract.BossKills = contract.Bosses;
            var reward = DungeonContracts.RewardOf(contract, player);
            var slotShown = DungeonContracts.PaidSlot(contract, player);
            int gold = inventory.Gold, sealsBefore = DungeonContracts.Seals, essence = EquipmentEnchantments.CountEssence(inventory);
            int items = Count(reward.Item);
            GameData.InCombat = false;
            check(DungeonContracts.Claim(contract, 0, out message), "claimed: " + message);
            check(!DungeonContracts.CanAccept(offer1, out string spent), "a claimed contract cannot be taken again: " + spent);
            log("  " + message);
            check(inventory.Gold == gold + reward.Gold, $"gold +{reward.Gold}");
            check(DungeonContracts.Seals == sealsBefore + reward.Seals, $"seals +{reward.Seals}");
            check(EquipmentEnchantments.CountEssence(inventory) == essence + reward.Essence, $"essence +{reward.Essence}");
            check(Count(reward.Item) == items + 1, $"received {reward.Item?.ItemName}");
            check(reward.Item != null && DungeonLoot.SlotFits(reward.Item.RequiredSlot, slotShown), $"the item is for the slot shown ({DungeonContracts.SlotName(slotShown)}, asked for {DungeonContracts.SlotName(offer1.Slot)})");
            check(slotShown == offer1.Slot || AreaLoot.Piece(contract.Scene, offer1.Slot, reward.Tier, player, contract.Id, DungeonContracts.RewardLevel(contract, player), contract.Grade) == null, "another slot only when the area has nothing for that one");

            var grand = DungeonContracts.GrandOffer;
            check(grand != null == player.Level >= 10, "a Grand Contract is offered from level 10");
            if (grand != null && DungeonContracts.Accept(grand, out message))
            {
                var held = DungeonContracts.Active.First(entry => entry.Kind == DungeonContracts.Kind.Grand);
                foreach (var cleared in new[] { "Krakengard", "Glowmere", "Undercity", "Bonepits" }) held.Cleared.Add(cleared);
                held.Progress = held.Cleared.Count;
                var scroll = FusionGameplay.ContractStatScroll(3, held.Tier);
                int scrolls = Count(scroll);
                reward = DungeonContracts.RewardOf(held, player);
                check(DungeonContracts.Claim(held, 3, out message), "claimed the Grand Contract: " + message);
                log("  " + message);
                check(Count(scroll) == scrolls + 1, $"received the chosen {scroll?.ItemName}");
                check(reward.Item != null && DungeonLoot.SlotFits(reward.Item.RequiredSlot, held.Slot) && DungeonLoot.ItemTier(reward.Item) >= 1 == held.Tier >= 1, $"the Grand Contract pays its {held.Slot}, tiered on Heroic Tiers ({reward.Item?.ItemName})");
            }

            // Fused pieces, up to +10, each rank dearer than the last.
            check(DungeonContracts.ShopRankPrices.Length == EquipmentFusion.MaxRank + 1 && Enumerable.Range(1, EquipmentFusion.MaxRank)
                .All(r => DungeonContracts.ShopRankPrices[r] > DungeonContracts.ShopRankPrices[r - 1]
                    && (r == 1 || DungeonContracts.ShopRankPrices[r] - DungeonContracts.ShopRankPrices[r - 1] > DungeonContracts.ShopRankPrices[r - 1] - DungeonContracts.ShopRankPrices[r - 2])),
                "each fusion rank costs more, by a growing step");
            check(string.Join(" ", Enumerable.Range(0, 11).Select(DungeonContracts.ShopBase)) == "8 8 10 10 12 12 14 14 16 16 18", "scrolls and pieces cost 8 seals on Normal to 18 on Tier 10");
            int basic = DungeonContracts.ShopBase(DungeonContracts.ContractTier);
            check(DungeonContracts.Price(DungeonContracts.Purchase.Scroll) == basic && DungeonContracts.Price(DungeonContracts.Purchase.Piece) == basic, $"a scroll and a piece cost {basic} seals on Tier {DungeonContracts.ContractTier}");
            foreach (int rank in new[] { 3, 10 })
            {
                int price = DungeonContracts.Price(DungeonContracts.Purchase.Piece, rank);
                seals.SetValue(null, price - 1);
                check(!DungeonContracts.Buy(DungeonContracts.Purchase.Piece, Item.SlotType.Chest, 0, out message, rank), $"+{rank} refused one seal short: {message}");
                seals.SetValue(null, price);
                check(DungeonContracts.Buy(DungeonContracts.Purchase.Piece, Item.SlotType.Chest, 0, out message, rank), "bought: " + message);
                var chest = DungeonContracts.ShopItem(DungeonContracts.Purchase.Piece, player, Item.SlotType.Chest, 0);
                var bag = inventory.StoredSlots.FirstOrDefault(entry => entry?.MyItem != null && entry.MyItem.Id == chest.Id && EquipmentFusion.RankOf(entry.Quantity) == rank);
                check(bag != null && DungeonContracts.Seals == 0, $"the +{rank} {chest?.ItemName} arrived and cost {price} seals");
                if (bag != null) { bag.MyItem = inventory.Empty; bag.Quantity = 1; }
            }
            inventory.UpdatePlayerInventory();

            seals.SetValue(null, 2 * basic + DungeonContracts.ShopEssence + 1);
            var charm = DungeonContracts.ShopItem(DungeonContracts.Purchase.Piece, player, Item.SlotType.Charm, 0);
            int charms = Count(charm);
            check(DungeonContracts.Buy(DungeonContracts.Purchase.Piece, Item.SlotType.Charm, 0, out message), "bought: " + message);
            check(Count(charm) == charms + 1, "the charm arrived");
            check(DungeonContracts.Buy(DungeonContracts.Purchase.Scroll, Item.SlotType.Charm, 2, out message), "bought: " + message);
            essence = EquipmentEnchantments.CountEssence(inventory);
            check(DungeonContracts.Buy(DungeonContracts.Purchase.Essence, Item.SlotType.Charm, 0, out message), "bought: " + message);
            check(EquipmentEnchantments.CountEssence(inventory) == essence + DungeonContracts.ShopEssenceCount, "essence bundle arrived");
            check(DungeonContracts.Seals == 1, "seals spent");
            check(!DungeonContracts.Buy(DungeonContracts.Purchase.Piece, Item.SlotType.Head, 0, out message), "refused without seals: " + message);
            seals.SetValue(null, DungeonContracts.ShopRebirth - 1);
            check(!DungeonContracts.Buy(DungeonContracts.Purchase.Rebirth, Item.SlotType.Head, 0, out message), "refused a Rebirth Scroll one seal short: " + message);
            seals.SetValue(null, DungeonContracts.ShopRebirth);
            int rebirths = FusionGameplay.RebirthScrollCount(inventory);
            check(DungeonContracts.Buy(DungeonContracts.Purchase.Rebirth, Item.SlotType.Head, 0, out message), "bought: " + message);
            check(FusionGameplay.RebirthScrollCount(inventory) == rebirths + 1 && DungeonContracts.Seals == 0, "the Rebirth Scroll arrived and cost every seal");
            seals.SetValue(null, 17);

            // The board, beside the dungeon's well.
            var well = GameObject.FindGameObjectsWithTag("Bind").FirstOrDefault(entry => entry.scene == SceneManager.GetActiveScene());
            if (well == null) { log("No well in " + scene + ": no screenshots."); yield break; }
            var actor = player.Myself;
            var controller = actor.GetComponent<CharacterController>();
            if (controller != null) controller.enabled = false;
            actor.transform.position = well.transform.position + 1.8f * well.transform.forward + .25f * Vector3.up;
            Physics.SyncTransforms();
            if (controller != null) controller.enabled = true;
            yield return new WaitForSecondsRealtime(1.5f);
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            var type = typeof(AscendantRealmsPlugin);
            foreach (var offer in DungeonContracts.Available.Take(2)) DungeonContracts.Accept(offer, out _);
            AccessTools.Field(type, "contractsOpen").SetValue(plugin, true);
            yield return new WaitForSecondsRealtime(1.5f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-contracts-{wantedClass}.png"));
            yield return new WaitForSecondsRealtime(1f);
            AccessTools.Field(type, "contractScroll").SetValue(plugin, new Vector2(0, 400));
            yield return new WaitForSecondsRealtime(1f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-contracts-{wantedClass}-2.png"));
            yield return new WaitForSecondsRealtime(1f);
            AccessTools.Field(type, "sealShop").SetValue(plugin, true);
            yield return new WaitForSecondsRealtime(1.5f);
            AccessTools.Field(type, "contractScroll").SetValue(plugin, Vector2.zero);
            AccessTools.Field(type, "shopRank").SetValue(plugin, 10);
            seals.SetValue(null, 230);
            yield return new WaitForSecondsRealtime(.5f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-contracts-{wantedClass}-shop.png"));
            yield return new WaitForSecondsRealtime(1f);
            AccessTools.Field(type, "contractScroll").SetValue(plugin, new Vector2(0, 2000));
            yield return new WaitForSecondsRealtime(1f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-contracts-{wantedClass}-shop2.png"));
            yield return new WaitForSecondsRealtime(1f);
            // The game's item window where hovering a reward opens it: right of the board.
            AccessTools.Field(type, "sealShop").SetValue(plugin, false);
            var board = (Rect)AccessTools.Field(type, "contractWindow").GetValue(plugin);
            var sample = DungeonContracts.Preview(DungeonContracts.Available.First(), player).Item;
            // Hovering a reward: the game's item window beside the board.
            AccessTools.Method(type, "DisplayRewardWindow").Invoke(plugin, new object[] { sample, new Vector2(board.xMax + 8, Screen.height - (board.y + 160)) });
            yield return new WaitForSecondsRealtime(1.5f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-contracts-{wantedClass}-hover.png"));
            var inspect = (GameObject)AccessTools.Field(typeof(ItemInfoWindow), "ParentWindow").GetValue(GameData.ItemInfoWindow);
            var corners = new Vector3[4];
            (inspect.transform as RectTransform)?.GetWorldCorners(corners);
            log($"Item window: active {inspect.activeInHierarchy}, corners {string.Join(" ", corners.Select(corner => corner.ToString()))}, board {board}, canvas {AccessTools.Field(typeof(ItemInfoWindow), "RootCanvasRect").GetValue(GameData.ItemInfoWindow)}");
            yield return new WaitForSecondsRealtime(1f);
        }

        // tiers=1: the Druid's and the Paladin's own spell tiers against a live enemy.
        private static IEnumerable<object> NativeTierSteps(Stats player, Action<string> log, Action<bool, string> Check)
        {
            var caster = player.Myself;
            var gameType = typeof(FusionGameplay);
            var game = AccessTools.Field(gameType, "active").GetValue(null);
            Check(game != null, "mod features active");
            if (game == null) yield break;
            var eventType = AccessTools.Inner(gameType, "SpellEvent");
            var druidApply = AccessTools.Method(gameType, "ApplyDruidNativeSpellTier");
            var paladinApply = AccessTools.Method(gameType, "ApplyPaladinNativeSpellTier");
            var rots = (System.Collections.IDictionary)AccessTools.Field(gameType, "druidRots").GetValue(game);
            var barriers = (System.Collections.IDictionary)AccessTools.Field(gameType, "barriers").GetValue(game);
            var convictionField = AccessTools.Field(gameType, "conviction");
            Spell Find(string name) => name == "Moonburst" ? GameData.SpellDatabase.SpellDatabase.First(spell => spell != null && spell.Id == "9311575")
                : GameData.SpellDatabase.SpellDatabase.First(spell => spell != null && spell.SpellName == name);
            bool Combatant(Character c) => c != null && c.Alive && c.MyNPC != null && !c.MyNPC.SimPlayer && !c.MyNPC.NeverAggro && !c.MyNPC.MiningNode
                && !c.MyNPC.TreasureChest && c.Master == null && c.MyFaction != Character.Faction.Player;
            var foes = UnityEngine.Object.FindObjectsOfType<NPC>().Select(npc => npc.GetComponent<Character>()).Where(Combatant)
                .OrderBy(c => Vector3.Distance(c.transform.position, caster.transform.position)).Take(4).ToList();
            Check(foes.Count >= 2, "two enemies to test on");
            if (foes.Count < 2) yield break;
            var foe = foes[0];
            var second = foes[1];
            void Warp(Character who, Vector3 at)
            {
                var agent = who.GetComponent<UnityEngine.AI.NavMeshAgent>();
                if (agent != null && agent.enabled && agent.isOnNavMesh) agent.Warp(at);
                else who.transform.position = at;
            }
            void Pin(Character who, float side, bool heal)
            {
                if (who == null || !who.Alive) return;
                Warp(who, caster.transform.position + caster.transform.forward * 3f + caster.transform.right * side);
                who.MyNPC.CurrentAggroTarget = caster;
                if (heal) who.MyStats.CurrentHP = who.MyStats.CurrentMaxHP;
            }
            // Vanilla resist rolls can swallow a whole hit; measure against unresisting enemies.
            var resistFields = typeof(Stats).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(field => (field.FieldType == typeof(int) || field.FieldType == typeof(float))
                    && System.Text.RegularExpressions.Regex.IsMatch(field.Name, "^(Current|Base)(MR|ER|PR|VR)$|Resist", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToArray();
            log("Resist fields cleared: " + string.Join(", ", resistFields.Select(field => field.Name)));
            void NoResists(Character who)
            {
                if (who == null) return;
                foreach (var field in resistFields) field.SetValue(who.MyStats, field.FieldType == typeof(int) ? (object)0 : 0f);
            }
            void Reset()
            {
                Pin(foe, 0f, true); Pin(second, 1.5f, true);
                NoResists(foe); NoResists(second);
                rots.Clear();
                barriers.Remove(caster);
                foreach (var name in new[] { "primalEssence", "solarEnergy", "lunarEnergy", "predatoryInstinct" })
                    AccessTools.Field(gameType, name).SetValue(game, 0);
                AccessTools.Field(gameType, "druidStormCharge").SetValue(game, default((int, float)));
                AccessTools.Field(gameType, "nextThornCull").SetValue(game, 0f);
                AccessTools.Field(gameType, "nextCelestialEruption").SetValue(game, 0f);
                SetConviction(0, 0);
                foreach (var name in new[] { "paladinSunders", "paladinSunderStacks" })
                    ((System.Collections.IDictionary)AccessTools.Field(gameType, name).GetValue(game)).Clear();
                AccessTools.Field(gameType, "nextNativeBonusOrb").SetValue(game, 0f);
                caster.MyStats.CurrentHP = caster.MyStats.CurrentMaxHP;
            }
            void SetConviction(int sun, int moon) => convictionField.SetValue(game, (caster, SceneManager.GetActiveScene().handle, sun, moon, Time.time + 30f));
            int seed = 0;
            int Fire(MethodInfo apply, string name, int rank, int amount, bool healing = false, bool periodic = false, Character target = null, int healthPercent = 100)
            {
                target ??= foe;
                target.MyStats.CurrentHP = Math.Max(1, target.MyStats.CurrentMaxHP * healthPercent / 100);
                int before = target.MyStats.CurrentHP;
                var effect = Activator.CreateInstance(eventType, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null,
                    new object[] { Find(name), caster, target.MyStats, amount, healing, periodic }, null);
                if (seed != 0) UnityEngine.Random.InitState(seed);
                bool handled = (bool)apply.Invoke(game, new object[] { player, effect, rank });
                Check(handled, $"{name} is handled by its class tiers");
                return before - target.MyStats.CurrentHP;
            }
            int Druid(string name, int rank, int amount, bool periodic = false, Character target = null, int healthPercent = 100) =>
                Fire(druidApply, name, rank, amount, false, periodic, target, healthPercent);
            int Paladin(string name, int rank, int amount, bool healing = false, Character target = null) =>
                Fire(paladinApply, name, rank, amount, healing, false, target);
            int Lost(Character who) => who.MyStats.CurrentMaxHP - who.MyStats.CurrentHP;
            Reset();
            yield return new WaitForSecondsRealtime(.5f);
            // The game rolls to resist each hit outright. Seed the roll so measured hits land and compare cleanly.
            Reset();
            seed = 0;
            for (int candidate = 1; candidate < 500 && seed == 0; candidate++)
            {
                UnityEngine.Random.InitState(candidate);
                bool landed = true;
                for (int i = 0; i < 10 && landed; i++)
                {
                    foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
                    landed = foe.MagicDamageMe(100, true, GameData.DamageType.Poison, caster, 0f, 100) > 0;
                }
                if (landed) seed = candidate;
            }
            log($"Seed with ten landing hits: {seed}");
            log($"Enemies {foe.MyStats.MyName} HP {foe.MyStats.CurrentMaxHP} and {second.MyStats.MyName} HP {second.MyStats.CurrentMaxHP}");

            foreach (var (name, kind) in new[] { ("Toxicity", "Rot"), ("Melting Bones", "Rot"), ("Necrotizing Bloom", "Rot"), ("Biting Vines", "Rot"),
                ("Blast of Thorns", "Thorn"), ("Cull the Unfit", "Thorn"), ("Theft of Life", "Moon"), ("Magic Bolt", "Moon"), ("Void Touch", "Moon"),
                ("Lightning", "Storm"), ("Jolt", "Storm"), ("Healing", "Mend"), ("Florablast", "Mend"), ("Group Heal", "Grove"), ("Regrowth", "Bloom"),
                ("Tangle", "None"), ("Summon Dire Wolf", "None"), ("Aura: Presence of Fernalla I", "None") })
                Check(FusionGameplay.DruidKindOf(Find(name)).ToString() == kind, $"Druid {name} is {kind} (got {FusionGameplay.DruidKindOf(Find(name))})");
            foreach (var (name, kind) in new[] { ("Moon Bolt", "Celestial"), ("Moonburst", "Celestial"), ("Voidblast", "Celestial"), ("Soluna's Touch", "Celestial"),
                ("Lunar Madness", "Challenge"), ("Celestial Pull", "Challenge"), ("Glare of Soluna", "Radiance"), ("Spectrum", "Radiance"), ("Sunburst", "Radiance"),
                ("Healing", "Mending"), ("Air of Intimidation", "None"), ("Aura: Presence of Soluna I", "None") })
                Check(FusionGameplay.PaladinKindOf(Find(name)).ToString() == kind, $"Paladin {name} is {kind} (got {FusionGameplay.PaladinKindOf(Find(name))})");

            // Druid rot: other rots and Primal Essence raise each tick; every 4th tick at +10 blooms.
            Reset();
            int lone = Druid("Toxicity", 2, 200, periodic: true);
            int paired = Druid("Melting Bones", 2, 200, periodic: true);
            Check(lone > 0 && paired > lone, $"A second rot raises the tick bonus ({lone} -> {paired})");
            Reset();
            AccessTools.Field(gameType, "primalEssence").SetValue(game, 5);
            int essence = Druid("Toxicity", 6, 200, periodic: true);
            Check(essence > lone, $"Primal Essence raises the +6 rot bonus ({essence})");
            Reset();
            int[] ticks = Enumerable.Range(0, 4).Select(_ => Druid("Toxicity", 10, 200, periodic: true)).ToArray();
            Check(ticks[3] > ticks[2], $"The 4th tick at +10 blooms ({string.Join(", ", ticks)}; second lost {Lost(second)})");
            caster.MyStats.CurrentHP = caster.MyStats.CurrentMaxHP / 2;
            int hpBefore = caster.MyStats.CurrentHP;
            Druid("Toxicity", 8, 400, periodic: true);
            Check(caster.MyStats.CurrentHP > hpBefore, $"A +8 rot tick heals the Druid ({caster.MyStats.CurrentHP - hpBefore})");
            log($"Rot ticks on a 200 tick: +2 alone {lone}, with a second rot {paired}, +6 with 5 Essence {essence}, +10 {string.Join("/", ticks)}");

            // Druid thorn: echo grows with rots; wounded targets take more; +10 culls into the pack.
            Reset();
            int thornPlain = Druid("Blast of Thorns", 2, 300);
            int thornEcho = Druid("Blast of Thorns", 4, 300);
            Druid("Toxicity", 4, 50, periodic: true); Druid("Melting Bones", 4, 50, periodic: true);
            int thornRots = Druid("Blast of Thorns", 4, 300);
            int thornLow = Druid("Blast of Thorns", 8, 300, healthPercent: 25);
            Check(thornPlain == 0 && thornEcho > 0 && thornRots > thornEcho && thornLow > thornRots,
                $"Thorns: +2 full health {thornPlain}, +4 {thornEcho}, +4 with 2 rots {thornRots}, +8 at 25% health {thornLow}");
            Reset();
            Druid("Cull the Unfit", 10, 300, healthPercent: 10);
            Check(Lost(second) > 0, $"Cull the Unfit +10 culls into the nearby enemy ({Lost(second)})");

            // Druid moon and storm: resources and the +10 riders.
            Reset();
            int moonNone = Druid("Magic Bolt", 4, 300);
            AccessTools.Field(gameType, "lunarEnergy").SetValue(game, 5);
            int moonFull = Druid("Magic Bolt", 4, 300);
            Check(moonNone > 0 && moonFull > moonNone, $"Lunar Energy raises the lunar echo ({moonNone} -> {moonFull})");
            Reset();
            Druid("Magic Bolt", 10, 300);
            Check(Lost(second) > 0, $"Magic Bolt +10 eclipses the nearby enemy ({Lost(second)})");
            Reset();
            int[] storm = Enumerable.Range(0, 3).Select(_ => Druid("Jolt", 10, 300)).ToArray();
            Check(storm[2] > storm[1] && Lost(second) > 0, $"The 3rd storm hit at +10 overcharges ({string.Join(", ", storm)}; arcs {Lost(second)})");

            // Druid rot spreads on death.
            Reset();
            Druid("Toxicity", 4, 120, periodic: true);
            foe.MyStats.CurrentHP = 0;
            AccessTools.Method(typeof(Character), "Die")?.Invoke(foe, Array.Empty<object>());
            float until = Time.realtimeSinceStartup + 5f;
            while (foe.Alive && Time.realtimeSinceStartup < until) { Pin(foe, 0f, false); Pin(second, 1.5f, false); yield return null; }
            for (int frame = 0; frame < 4; frame++) { Pin(second, 1.5f, false); yield return null; }
            // The spread's first tick can be fully resisted by vanilla's poison roll, so the rot moving is what counts.
            Check(!foe.Alive && rots.Contains(second), $"A rotting enemy's death spreads the rot (dead {!foe.Alive}, rot moved {rots.Contains(second)}, next lost {Lost(second)})");
            foe = foes.Skip(2).FirstOrDefault(Combatant) ?? second;
            if (foe == second) second = foes.Skip(3).FirstOrDefault(Combatant) ?? second;

            // Druid healing.
            Reset();
            bool combat = GameData.InCombat;
            GameData.InCombat = true;
            caster.MyStats.CurrentHP = caster.MyStats.CurrentMaxHP / 2;
            Fire(druidApply, "Healing", 10, 400, healing: true, target: caster, healthPercent: 50);
            int afterHeal = caster.MyStats.CurrentHP;
            Check(barriers.Contains(caster), "Healing +10 wards the ally");
            yield return new WaitForSecondsRealtime(3.4f);
            Check(caster.MyStats.CurrentHP > afterHeal, $"Lifebloom heals again 3s later (+{caster.MyStats.CurrentHP - afterHeal})");
            barriers.Remove(caster);
            Fire(druidApply, "Group Heal", 10, 300, healing: true, target: caster, healthPercent: 40);
            Check(barriers.Contains(caster), "Group Heal +10 wards the ally");
            int bloomBefore = Math.Max(1, caster.MyStats.CurrentMaxHP / 3);
            for (int i = 0; i < 6; i++) Fire(druidApply, "Regrowth", 10, 100, healing: true, periodic: true, target: caster, healthPercent: 33);
            Check(caster.MyStats.CurrentHP > bloomBefore, $"Regrowth +10 ticks heal extra ({caster.MyStats.CurrentHP - bloomBefore})");

            // Paladin celestial strikes: orbs raise the echo; Sunder; eruption at 5.
            Reset();
            Pin(foe, 0f, true); Pin(second, 1.5f, true);
            int celestialNone = Paladin("Moon Bolt II", 4, 300);
            SetConviction(2, 3);
            int celestialHeld = Paladin("Moon Bolt II", 4, 300);
            Check(celestialNone > 0 && celestialHeld > celestialNone, $"Held orbs raise the orb echo ({celestialNone} -> {celestialHeld})");
            Paladin("Moon Bolt II", 6, 300);
            Check((bool)AccessTools.Method(gameType, "HasSunder").Invoke(game, new object[] { foe }), "Moon Bolt II +6 adds a Sunder stack");
            int marked = Paladin("Moon Bolt II", 8, 300);
            SetConviction(0, 5);
            int erupt = Paladin("Moon Bolt II", 10, 300);
            Check(erupt > marked && Lost(second) > 0, $"At 5 Moon orbs +10 erupts ({marked} -> {erupt}; splash {Lost(second)})");
            log($"Moon Bolt II on a 300 hit: +4 {celestialNone}, +4 with 5 orbs {celestialHeld}, +8 Sundered {marked}, +10 eruption {erupt}");

            // Paladin challenge and radiance land without damage.
            Reset();
            int rebuke = Paladin("Lunar Madness", 10, 0, healing: true);
            Check(rebuke > 0 && (bool)AccessTools.Method(gameType, "HasSunder").Invoke(game, new object[] { foe }) && barriers.Contains(caster),
                $"Lunar Madness +10: Rebuke {rebuke}, Sunder, and a ward");
            Reset();
            int radiant = Paladin("Spectrum", 10, 0, healing: true);
            Check(radiant > 0 && Lost(second) > 0, $"Spectrum +10 Radiant Burst hits the target and its neighbour ({radiant}, {Lost(second)})");

            // Paladin heal: ward and Retribution on the enemy fighting the healed ally.
            Reset();
            Pin(foe, 0f, true);
            Fire(paladinApply, "Healing", 10, 400, healing: true, target: caster, healthPercent: 30);
            Check(barriers.Contains(caster) && Lost(foe) > 0, $"Healing +10 wards and smites the attacker ({Lost(foe)})");
            GameData.InCombat = combat;
            caster.MyStats.CurrentHP = caster.MyStats.CurrentMaxHP;

            // Tier text for both classes.
            var milestones = AccessTools.Method(gameType, "DruidNativeSpellMilestones");
            Check(milestones.Invoke(null, new object[] { Find("Toxicity"), 10, true }) != null, "Druid rot tier text exists");
            Check(AccessTools.Method(gameType, "PaladinNativeSpellMilestones").Invoke(null, new object[] { Find("Lunar Madness"), 10, true }) != null, "Paladin taunt tier text exists");
        }
        private static IEnumerable<object> ReaverSteps(Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            var caster = player.Myself;
            var gameType = typeof(FusionGameplay);
            var game = AccessTools.Field(gameType, "active").GetValue(null);
            Check(game != null && FusionTestSession.IsActive(player), "mod features active for the Reaver");
            if (game == null) yield break;
            var eventType = AccessTools.Inner(gameType, "SpellEvent");
            var apply = AccessTools.Method(gameType, "ApplyReaverNativeSpellTier");
            var corruptionOn = AccessTools.Method(gameType, "CorruptionOn");
            var corrupt = AccessTools.Method(gameType, "Corrupt");
            var gainSouls = AccessTools.Method(gameType, "GainSouls");
            var soulsField = AccessTools.Field(gameType, "reaverSouls");
            var gates = (System.Collections.IDictionary)AccessTools.Field(gameType, "reaverSoulGates").GetValue(game);
            Spell Find(string name) => GameData.SpellDatabase.SpellDatabase.First(spell => spell != null && spell.SpellName == name);

            var foe = UnityEngine.Object.FindObjectsOfType<NPC>().Select(npc => npc.GetComponent<Character>())
                .Where(c => c != null && c.Alive && c.MyNPC != null && !c.MyNPC.SimPlayer && !c.MyNPC.NeverAggro && !c.MyNPC.MiningNode && !c.MyNPC.TreasureChest && c.Master == null && c.MyFaction != Character.Faction.Player)
                .OrderBy(c => Vector3.Distance(c.transform.position, caster.transform.position)).FirstOrDefault();
            Check(foe != null, "an enemy to test on");
            if (foe == null) yield break;
            var second = UnityEngine.Object.FindObjectsOfType<NPC>().Select(npc => npc.GetComponent<Character>())
                .FirstOrDefault(c => c != null && c != foe && c.Alive && c.MyNPC != null && !c.MyNPC.SimPlayer && !c.MyNPC.NeverAggro && !c.MyNPC.MiningNode && !c.MyNPC.TreasureChest && c.Master == null && c.MyFaction != Character.Faction.Player);
            // Enemies move on the navmesh: warp the agent, or a plain move is undone.
            void Warp(Character who, Vector3 at)
            {
                var agent = who.GetComponent<UnityEngine.AI.NavMeshAgent>();
                if (agent != null && agent.enabled && agent.isOnNavMesh) agent.Warp(at);
                else who.transform.position = at;
            }
            void Place(Character who, float side)
            {
                if (who == null) return;
                Warp(who, caster.transform.position + caster.transform.forward * 3f + caster.transform.right * side);
                who.MyNPC.CurrentAggroTarget = caster;
                who.MyStats.CurrentHP = who.MyStats.CurrentMaxHP;
            }
            // Teleported enemies walk home; keep them beside the player while a check needs them close.
            void Pin(Character who, float side)
            {
                if (who == null || !who.Alive) return;
                Warp(who, caster.transform.position + caster.transform.forward * 3f + caster.transform.right * side);
                who.MyNPC.CurrentAggroTarget = caster;
            }
            Place(foe, 0f); Place(second, 1.5f);
            Physics.SyncTransforms();
            yield return new WaitForSecondsRealtime(.5f);
            log($"Enemy {foe.MyStats.MyName} level {foe.MyStats.Level} HP {foe.MyStats.CurrentHP}/{foe.MyStats.CurrentMaxHP}");

            int Corruption(Character who) => (int)corruptionOn.Invoke(game, new object[] { who });
            int Souls() => (int)soulsField.GetValue(game);
            void Reset()
            {
                Place(foe, 0f); Place(second, 1.5f);
                corruptionOn.Invoke(game, new object[] { foe });
                ((System.Collections.IDictionary)AccessTools.Field(gameType, "corruption").GetValue(game)).Clear();
                soulsField.SetValue(game, 0);
                gates.Clear();
            }
            int Fire(string name, int rank, int amount, bool healing = false, bool periodic = false, Character target = null)
            {
                target ??= foe;
                target.MyStats.CurrentHP = target.MyStats.CurrentMaxHP;
                int before = target.MyStats.CurrentHP;
                var effect = Activator.CreateInstance(eventType, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null,
                    new object[] { Find(name), caster, target.MyStats, amount, healing, periodic }, null);
                bool handled = (bool)apply.Invoke(game, new object[] { player, effect, rank });
                Check(handled, name + " is handled by the Reaver tiers");
                return before - target.MyStats.CurrentHP;
            }

            // Kinds.
            foreach (var (name, kind) in new[] { ("Void Bolt", "Nuke"), ("Void Chaos", "Nuke"), ("Theft of Life", "Drain"), ("Devour", "Drain"), ("Mutual Ache", "Mutual"),
                ("Waste", "Blight"), ("Necrosis", "Blight"), ("Corrupting Void", "Blight"), ("Atrophy", "Blight"), ("Instill Fear", "Dread"), ("Dark Ritual", "Offering"),
                ("Emit Vitae", "Offering"), ("Affinity for Suffering", "Suffering"), ("Atonic Howl", "Hex"), ("Sivakaya's Dismay", "Hex"), ("Aura: Rising Shadows I", "None") })
                Check(FusionGameplay.ReaverKindOf(Find(name)).ToString() == kind, $"{name} is a {kind} spell (got {FusionGameplay.ReaverKindOf(Find(name))})");

            // Nuke: Corruption, echo, Soul, Void Collapse.
            Reset();
            int plain = Fire("Void Bolt", 2, 200);
            Check(Corruption(foe) == 1 && plain == 0, $"Void Bolt +2 corrupts 1 with no echo (corruption {Corruption(foe)}, damage {plain})");
            Reset();
            int echo4 = Fire("Void Bolt", 4, 200);
            Check(echo4 > 0, $"Void Bolt +4 echoes (dealt {echo4})");
            Reset();
            corrupt.Invoke(game, new object[] { foe, 3 });
            int echo8 = Fire("Void Bolt", 8, 200);
            Check(Corruption(foe) == 5 && Souls() == 1 && echo8 > echo4, $"Void Bolt +8 on 3 stacks: 5 corruption, 1 Soul, bigger echo (corruption {Corruption(foe)}, souls {Souls()}, dealt {echo8} vs {echo4})");
            int collapse = Fire("Void Bolt", 10, 200);
            Check(Corruption(foe) == 0 && collapse > echo8, $"Void Bolt +10 at 5 stacks collapses (corruption {Corruption(foe)}, dealt {collapse})");
            log($"Void Bolt damage on a 200 hit: +4 {echo4}, +8 with 3 stacks {echo8}, +10 collapse {collapse}");

            // Drain: Souls add damage and heal; low-health target gives a Soul; +10 consumes Corruption.
            Reset();
            gainSouls.Invoke(game, new object[] { 5 });
            soulsField.SetValue(game, 5);
            caster.MyStats.CurrentHP = caster.MyStats.CurrentMaxHP / 2;
            int healthBefore = caster.MyStats.CurrentHP;
            int drain = Fire("Theft of Life", 8, 200);
            Check(drain > 0 && caster.MyStats.CurrentHP > healthBefore && Corruption(foe) == 1, $"Theft of Life +8 with 5 Souls: damage {drain}, healed {caster.MyStats.CurrentHP - healthBefore}, corruption {Corruption(foe)}");
            corrupt.Invoke(game, new object[] { foe, 3 });
            int consumed = Fire("Theft of Life", 10, 200);
            Check(consumed > drain && Corruption(foe) == 1, $"Theft of Life +10 consumes Corruption and leaves a fresh stack (dealt {consumed}, corruption {Corruption(foe)})");

            // Mutual: missing health scales the echo.
            Reset();
            caster.MyStats.CurrentHP = caster.MyStats.CurrentMaxHP;
            int fullHealth = Fire("Mutual Ache", 4, 200);
            Reset();
            caster.MyStats.CurrentHP = caster.MyStats.CurrentMaxHP * 3 / 10;
            int lowHealth = Fire("Mutual Ache", 6, 200);
            Check(fullHealth == 0 && lowHealth > 0 && Souls() == 1 && Corruption(foe) == 2, $"Mutual Ache: no echo at full health, echo {lowHealth} at 30% health, 1 Soul, 2 Corruption");
            caster.MyStats.CurrentHP = caster.MyStats.CurrentMaxHP;

            // Blight: ticks gain from Corruption; a death hands it on.
            Reset();
            corrupt.Invoke(game, new object[] { foe, 5 });
            int tick = Fire("Necrosis", 10, 200, periodic: true);
            Check(tick > 0, $"Necrosis +10 tick on 5 Corruption deals bonus and rupture damage ({tick})");
            if (second != null)
            {
                Reset();
                Fire("Waste", 6, 100, periodic: true);
                log($"Before the death: second {second.MyStats.MyName} alive {second.Alive} engaged-at {second.MyNPC.CurrentAggroTarget?.MyStats?.MyName} distance {Vector3.Distance(second.transform.position, foe.transform.position):0.0}");
                var blighted = (System.Collections.IDictionary)AccessTools.Field(gameType, "reaverBlighted").GetValue(game);
                log($"Blighted before: {blighted.Count}, die method {AccessTools.Method(typeof(Character), "Die") != null}");
                foe.MyStats.CurrentHP = 0;
                AccessTools.Method(typeof(Character), "Die")?.Invoke(foe, Array.Empty<object>());
                log($"Right after: alive {foe.Alive}, null {foe == null}, blighted {blighted.Count}, near {string.Join(",", AccessTools.Method(gameType, "EnemiesNear").Invoke(null, new object[] { caster, foe.transform.position, 8f }) is IEnumerable<Character> near ? near.Select(c => c.MyStats.MyName) : new string[0])}");
                float waitUntil = Time.realtimeSinceStartup + 5f;
                while (foe.Alive && Time.realtimeSinceStartup < waitUntil) { Pin(foe, 0f); Pin(second, 1.5f); yield return null; }
                for (int frame = 0; frame < 3; frame++) { Pin(second, 1.5f); yield return null; }
                log($"Positions: foe {foe.transform.position} second {second.transform.position} me {caster.transform.position}");
                log($"Died after the wait: alive {foe.Alive}, blighted {blighted.Count}, souls {Souls()}");
                for (int frame = 0; frame < 5; frame++) { yield return null; log($"frame {frame}: blighted {blighted.Count}, souls {Souls()}, wolf {Corruption(second)}"); }
                yield return new WaitForSecondsRealtime(.5f);
                log($"Later: blighted {blighted.Count}, souls {Souls()}, second alive {second.Alive}, corruption {Corruption(second)}, all: {string.Join(",", ((System.Collections.IDictionary)AccessTools.Field(gameType, "corruption").GetValue(game)).Keys.Cast<Character>().Select(c => c.MyStats.MyName))}");
                Check(!foe.Alive && Souls() >= 1 && Corruption(second) >= 2, $"A blighted enemy dying gives a Soul and corrupts the next (alive {foe.Alive}, souls {Souls()}, next corruption {Corruption(second)})");
            }

            // Dread, Hex, Offering: Corruption and Souls from non-damaging spells.
            var living = new[] { foe, second }.FirstOrDefault(c => c != null && c.Alive);
            if (living != null)
            {
                Reset();
                Fire("Instill Fear", 6, 0, healing: true, target: living);
                Check(Corruption(living) == 2 && Souls() == 1, $"Instill Fear +6: 2 Corruption, 1 Soul (got {Corruption(living)}, {Souls()})");
                corrupt.Invoke(game, new object[] { living, 3 });
                int burst = Fire("Instill Fear", 10, 0, healing: true, target: living);
                Check(burst > 0, $"Instill Fear +10 Terror Burst deals damage ({burst})");
                Reset();
                Fire("Atonic Howl", 8, 0, healing: true, target: living);
                Check(Corruption(living) == 2, $"Atonic Howl +8 corrupts 2 ({Corruption(living)})");
            }
            Reset();
            bool combat = GameData.InCombat;
            GameData.InCombat = true;
            Fire("Dark Ritual", 10, 0, healing: true, target: caster);
            Check(Souls() == 2, $"Dark Ritual +10 in combat gives 2 Souls ({Souls()})");
            GameData.InCombat = combat;

            // Tier text in the spell finder.
            var sections = FusionGameplay.SpellTierSections(Find("Void Chaos"), 10);
            string text = string.Join(" | ", sections.SelectMany(section => section.Lines));
            Check(text.Contains("Void Collapse"), "Void Chaos tier text names the Void Collapse");
            log("Void Chaos tiers: " + text);

            // Keystone tSpell tBook: a real tCast earns XP, and tBook raises tDamage and wards.
            {
                var tTorment = FusionGameplay.ReaverArt.MutualTorment;
                string tKey = FusionGameplay.ReaverMasteryKey(tTorment);
                var tBook = AccessTools.Field(gameType, "currentMastery").GetValue(game);
                var tProgress = AccessTools.Method(tBook.GetType(), "Progress");
                var tAward = AccessTools.Method(tBook.GetType(), "AwardPrecise");
                (int Level, int Progress, int Next) Xp() => ((int, int, int))tProgress.Invoke(tBook, new object[] { tKey });
                var tRoot = AccessTools.Field(gameType, "worldroot").GetValue(game);
                var tAtlas = AccessTools.Property(tRoot.GetType(), "CurrentAtlas").GetValue(tRoot);
                var tOwned = (bool[,])AccessTools.Field(tAtlas.GetType(), "Owned").GetValue(tAtlas);
                bool tWasOwned = tOwned[10, 18];
                tOwned[10, 18] = true;
                var tTarget = new[] { foe, second }.FirstOrDefault(c => c != null && c.Alive);
                if (tTarget != null)
                {
                    Pin(tTarget, 0f);
                    tTarget.MyStats.CurrentHP = tTarget.MyStats.CurrentMaxHP;
                    GameData.PlayerControl.CurrentTarget = tTarget;
                    AccessTools.Field(gameType, "reaverGlobalUntil").SetValue(game, 0f);
                    ((float[])AccessTools.Field(gameType, "reaverCooldowns").GetValue(game))[(int)tTorment] = 0f;
                    AccessTools.Field(gameType, "masteryCreditWindows").GetValue(game).GetType().GetMethod("Clear").Invoke(AccessTools.Field(gameType, "masteryCreditWindows").GetValue(game), null);
                    caster.MyStats.CurrentMana = caster.MyStats.GetCurrentMaxMana();
                    // Another test may have left it at the highest level, where nothing more is earned.
                    if (Xp().Level == SpellMasteryBook.MaxLevel) AccessTools.Method(tBook.GetType(), "RebirthSkill").Invoke(tBook, new object[] { tKey, true });
                    var tBefore = Xp();
                    bool tCast = (bool)AccessTools.Method(gameType, "CastReaverArt").Invoke(game, new object[] { tTorment });
                    var tAfter = Xp();
                    log($"Mutual Torment cast {tCast} ({AccessTools.Property(gameType, "Status")?.GetValue(game) ?? AccessTools.Field(gameType, "Status")?.GetValue(game)}): XP {tBefore.Level}:{tBefore.Progress} -> {tAfter.Level}:{tAfter.Progress}");
                    Check(tCast && (tAfter.Level > tBefore.Level || tAfter.Progress > tBefore.Progress), "Casting Mutual Torment earns spell XP");
                    // The torment, its Corruption and a Reaper's Mark show in the target's debuff row.
                    ((System.Collections.Generic.Dictionary<Character, float>)AccessTools.Field(gameType, "reaperMarks").GetValue(game))[tTarget] = Time.time + 12f;
                    for (int frame = 0; frame < 3; frame++) yield return null;
                    var targetIcons = (System.Collections.Generic.List<TargetStatusIcon>)AccessTools.Field(typeof(ShowTargetEffects), "AllIcons").GetValue(GameData.NPCEffects);
                    var shown = targetIcons.Where(icon => icon != null && !icon.IsEmpty() && icon.Effect != null).Select(icon => icon.Effect.SpellName).ToArray();
                    log("Target debuff row: " + string.Join(" · ", shown));
                    Check(shown.Contains("Mutual Torment"), "Mutual Torment shows on the enemy");
                    Check(shown.Any(name => name.StartsWith("Corruption")), "Corruption shows on the enemy");
                    Check(shown.Contains("Reaper's Mark"), "Reaper's Mark shows on the enemy");
                }
                tOwned[10, 18] = tWasOwned;
                var tDamage = AccessTools.Method(gameType, "ReaverDamage");
                var tWard = AccessTools.Method(gameType, "DreadWard");
                int Damage(bool periodic) => (int)tDamage.Invoke(game, new object[] { player, tTorment, 400f, periodic });
                int Ward() => (int)tWard.Invoke(game, new object[] { FusionGameplay.ReaverArt.SoulBarrier, 500 });
                int tickBefore = Damage(true), hitBefore = Damage(false), wardBefore = Ward();
                for (int i = 0; i < 30 && Xp().Level < 30; i++) tAward.Invoke(tBook, new object[] { tKey, 1_000_000 });
                string tBarrierKey = FusionGameplay.ReaverMasteryKey(FusionGameplay.ReaverArt.SoulBarrier);
                for (int i = 0; i < 30; i++) tAward.Invoke(tBook, new object[] { tBarrierKey, 1_000_000 });
                int tickAfter = Damage(true), hitAfter = Damage(false), wardAfter = Ward();
                log($"Mastery level {Xp().Level}: tick {tickBefore} -> {tickAfter}, hit {hitBefore} -> {hitAfter}; Soul Barrier ward {wardBefore} -> {wardAfter}");
                // With no mastery a hit and a tick of the same power are equal; mastery adds three times as much to the hit.
                Check(tickAfter >= tickBefore && hitAfter >= hitBefore && hitAfter > tickAfter,
                    "Mastery raises Reaver keystone hits and ticks");
                Check(wardAfter > 500, "Mastery raises Reaver keystone wards above their base");
                var tSpell = (Spell)AccessTools.Method(gameType, "ReaverSpell").Invoke(game, new object[] { tTorment });
                var tLines = ((string[] Current, string[] Banked))AccessTools.Method(gameType, "MasteryBreakdown").Invoke(null, new object[] { tSpell, player });
                log("Mutual Torment hover: " + string.Join(" · ", tLines.Current));
                Check(tLines.Current.Any(line => line.Contains("damage/tick")), "The hover lists the mastery bonus");
                float tRecharge = (float)AccessTools.Method(gameType, "ReaverRecharge").Invoke(game, new object[] { tTorment });
                log($"Mutual Torment recharge {tRecharge:0.##}s");
                Check(tRecharge >= 12f, "Mutual Torment recharge is at least its 12s duration");
                // Reaver windows sit on the buff bar while they last.
                AccessTools.Field(gameType, "shroudUntil").SetValue(game, Time.time + 8f);
                AccessTools.Method(gameType, "UpdateReaverStatus").Invoke(game, new object[] { player });
                var shroud = player.StatusEffects.FirstOrDefault(s => s != null && s.Effect != null && s.Effect.SpellName == "Shroud");
                log($"Shroud on the buff bar: {(shroud != null ? shroud.Duration + " ticks" : "missing")}");
                Check(shroud != null && shroud.Duration >= 2f, "Shroud shows on your buff bar");
                AccessTools.Field(gameType, "shroudUntil").SetValue(game, 0f);
                AccessTools.Method(gameType, "UpdateReaverStatus").Invoke(game, new object[] { player });
                Check(!player.StatusEffects.Any(s => s != null && s.Effect != null && s.Effect.SpellName == "Shroud"), "Shroud leaves the buff bar when it ends");

                // Every art's look is built from vanilla parts that exist, with its own impact sound.
                var prefabOf = AccessTools.Method(typeof(KeystoneVisuals), "PaladinNativePrefab", new[] { typeof(string) });
                var animator = caster.GetMyAnim();
                var triggers = new System.Collections.Generic.HashSet<string>(animator.parameters.Select(p => p.name));
                var missing = new System.Collections.Generic.List<string>();
                var impactClips = new System.Collections.Generic.Dictionary<string, string>();
                var allSpells = GameData.SpellDatabase.SpellDatabase.Where(s => s != null).ToArray();
                AudioClip Clip(string name, bool charge) => allSpells.Where(s => s.SpellName == name).Select(s => charge ? s.ChargeSound : s.CompleteSound).FirstOrDefault(c => c);
                foreach (FusionGameplay.ReaverArt art in System.Enum.GetValues(typeof(FusionGameplay.ReaverArt)))
                {
                    var look = KeystoneVisuals.LookOf(art);
                    foreach (var part in new[] { look.WindUp, look.Trail, look.Missile, look.Drain, look.Ground, look.Aura }.Concat(look.Impact))
                        if (part != null && prefabOf.Invoke(null, new object[] { part }) == null) missing.Add($"{art}: effect {part}");
                    if (look.Anim != "Cast" && !triggers.Contains(look.Anim)) missing.Add($"{art}: animation {look.Anim}");
                    if (look.Echo != null && !triggers.Contains(look.Echo)) missing.Add($"{art}: animation {look.Echo}");
                    if (!Clip(look.ChargeSound, true)) missing.Add($"{art}: wind-up sound {look.ChargeSound}");
                    var clip = Clip(look.ImpactSound, false);
                    if (!clip) missing.Add($"{art}: impact sound {look.ImpactSound}");
                    else if (impactClips.TryGetValue(clip.name, out var other)) missing.Add($"{art}: impact sound {clip.name} also used by {other}");
                    else impactClips[clip.name] = art.ToString();
                }
                log("Reaver looks: " + (missing.Count == 0 ? "all 40 complete" : string.Join("; ", missing)));
                Check(missing.Count == 0, "Every Reaver art has its own complete vanilla look and sound");

                // The drawn forms: Void Lance's spear, Mutual Torment's chain, Devour's maw. Frame the target and
                // save a picture of each mid-animation.
                var shapeTarget = new[] { foe, second }.FirstOrDefault(c => c != null && c.Alive)
                    ?? UnityEngine.Object.FindObjectsOfType<NPC>().Select(npc => npc.GetComponent<Character>())
                        .Where(c => c != null && c.Alive && c.MyNPC != null && !c.MyNPC.SimPlayer && !c.MyNPC.MiningNode && !c.MyNPC.TreasureChest && c.Master == null && c.MyFaction != Character.Faction.Player)
                        .OrderBy(c => Vector3.Distance(c.transform.position, caster.transform.position)).FirstOrDefault();
                var camera = Camera.main ?? UnityEngine.Object.FindObjectsOfType<Camera>().FirstOrDefault(c => c.enabled);
                log($"Shape setup: target {(shapeTarget ? shapeTarget.MyStats.MyName : "none")}, camera {(camera ? camera.name : "none")}");
                if (shapeTarget != null)
                {
                    float settle = Time.realtimeSinceStartup + 3f;
                    while (Time.realtimeSinceStartup < settle) { Place(shapeTarget, 3.5f); shapeTarget.MyStats.CurrentHP = 1000000; yield return null; }
                }
                if (shapeTarget != null && camera != null)
                {
                    var side = Vector3.Cross(shapeTarget.transform.position - caster.transform.position, Vector3.up).normalized;
                    var mid = (caster.transform.position + shapeTarget.transform.position) * .5f;
                    string shots = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "ascendant-shape-");
                    IEnumerator<object> Shoot(string name, float after)
                    {
                        float until = Time.realtimeSinceStartup + after;
                        while (Time.realtimeSinceStartup < until)
                        {
                            Pin(shapeTarget, 3.5f);
                            shapeTarget.MyStats.CurrentHP = 1000000;
                            yield return null;
                        }
                        ScreenCapture.CaptureScreenshot(shots + name + ".png");
                        shapeTarget.MyStats.CurrentHP = 1000000;
                        yield return null;
                    }
                    var lance = KeystoneVisuals.ReaverLance(caster.transform.position + Vector3.up * 1.05f, shapeTarget.transform, .5f, new Color(.62f, .36f, 1f));
                    var e = Shoot("lance", .3f); while (e.MoveNext()) yield return e.Current;
                    int lanceLines = lance ? lance.GetComponentsInChildren<LineRenderer>().Count(l => l.positionCount >= 2) : 0;
                    var chain = KeystoneVisuals.ReaverChain(caster.transform, shapeTarget.transform, 3f, new Color(.62f, .36f, 1f));
                    e = Shoot("chain", .8f); while (e.MoveNext()) yield return e.Current;
                    int chainLinks = chain ? chain.GetComponentsInChildren<LineRenderer>().Count(l => l.enabled && l.loop && l.positionCount > 4) : 0;
                    var maw = KeystoneVisuals.ReaverMaw(shapeTarget.transform, new Color(.86f, .18f, .32f));
                    e = Shoot("maw-open", .17f); while (e.MoveNext()) yield return e.Current;
                    e = Shoot("maw-bite", .2f); while (e.MoveNext()) yield return e.Current;
                    int mawLines = maw ? maw.GetComponentsInChildren<LineRenderer>().Count(l => l.positionCount >= 2) : 0;
                    float wait = Time.realtimeSinceStartup + 3.5f;
                    while (Time.realtimeSinceStartup < wait) { shapeTarget.MyStats.CurrentHP = 1000000; yield return null; }
                    shapeTarget.MyStats.CurrentHP = shapeTarget.MyStats.CurrentMaxHP;
                    bool cleared = !lance && !chain && !maw;
                    log($"Shapes: lance lines {lanceLines}, chain links {chainLinks}, maw lines {mawLines}, cleared {cleared}");
                    Check(lanceLines >= 5 && chainLinks >= 12 && mawLines >= 8 && cleared, "Void Lance, Mutual Torment and Devour draw their spear, chain and maw, then clear");
                }
                else Check(false, "Shape test setup");
            }
            // Tiered gear: every piece has its own affix mix, the stats reach combat, blocks halve hits, and class
            // signature pieces strengthen their part of the kit.
            {
                var inv = GameData.PlayerInv;
                Item.SlotType SlotOf(ItemIcon icon) => AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType")(icon);
                ItemIcon Slot(Item.SlotType type) => inv.EquipmentSlots.FirstOrDefault(icon => icon != null && SlotOf(icon) == type);
                var pieces = new List<Item>();
                for (int fam = 0; fam < 6; fam++)
                    for (int ent = 0; ent < 3; ent++)
                    {
                        Item piece = null;
                        try { piece = DungeonLoot.Drop(fam, 5, ent); } catch (Exception) { }
                        if (piece != null) pieces.Add(piece);
                    }
                var mixes = pieces.Select(piece => string.Join(",", DungeonLoot.ItemAffixes(piece).Select(a => DungeonLoot.AffixText(a.Affix, a.Amount)))).ToList();
                foreach (var piece in pieces.Take(6)) log($"  {piece.ItemName}: {piece.Lore.Split('\n').LastOrDefault()}");
                Check(pieces.Count >= 10 && pieces.All(piece => piece.Lore.Contains("Affixes · ")), $"tiered pieces list their affixes ({pieces.Count} pieces)");
                Check(mixes.Distinct().Count() == mixes.Count, $"every Tier 5 piece has its own affix mix ({mixes.Distinct().Count()}/{mixes.Count})");
                var counts = new HashSet<int>();
                for (int fam = 0; fam < 14; fam++)
                {
                    Item piece = null;
                    try { piece = DungeonLoot.Drop(fam, 7, 0); } catch (Exception) { }
                    if (piece != null) counts.Add(DungeonLoot.ItemAffixes(piece).Count);
                }
                Check(counts.Contains(2) && counts.Contains(4), $"trash pieces carry 2 affixes and Tier 7 boss pieces 4 ({string.Join(",", counts)})");

                // Equip a piece with a constellation affix and one with an enchantment affix and see the totals move.
                int wasRank = 1;
                (Item Piece, ItemIcon Slot, Item Was) Wear(Item piece)
                {
                    var slot = Slot(piece.RequiredSlot);
                    if (slot == null) return default;
                    var was = slot.MyItem;
                    wasRank = slot.Quantity;
                    slot.Quantity = 1;
                    slot.MyItem = piece;
                    inv.UpdatePlayerInventory();
                    EquipmentEnchantments.Invalidate();
                    return (piece, slot, was);
                }
                void TakeOff((Item Piece, ItemIcon Slot, Item Was) worn)
                {
                    if (worn.Slot == null) return;
                    worn.Slot.MyItem = worn.Was ?? inv.Empty;
                    worn.Slot.Quantity = wasRank;
                    inv.UpdatePlayerInventory();
                    EquipmentEnchantments.Invalidate();
                }
                var atlasPiece = pieces.FirstOrDefault(piece => Slot(piece.RequiredSlot) != null && DungeonLoot.ItemAffixes(piece).Any(a => a.Affix.Hook == DungeonLoot.AffixHook.Atlas));
                if (atlasPiece != null)
                {
                    var stat = DungeonLoot.ItemAffixes(atlasPiece).First(a => a.Affix.Hook == DungeonLoot.AffixHook.Atlas);
                    int before = DungeonLoot.AttunedBonus(stat.Affix.Atlas);
                    var worn = Wear(atlasPiece);
                    yield return null;
                    int afterAffix = DungeonLoot.AttunedBonus(stat.Affix.Atlas);
                    TakeOff(worn);
                    Check(Mathf.Abs(afterAffix - before - stat.Amount) <= 1f, $"a worn constellation affix adds to {stat.Affix.Atlas} ({before} -> {afterAffix}, +{stat.Amount})");
                }
                else Check(false, "a piece with a constellation affix");
                var enchantPiece = pieces.FirstOrDefault(piece => Slot(piece.RequiredSlot) != null && DungeonLoot.ItemAffixes(piece).Any(a => a.Affix.Hook == DungeonLoot.AffixHook.Enchant));
                if (enchantPiece != null)
                {
                    var stat = DungeonLoot.ItemAffixes(enchantPiece).First(a => a.Affix.Hook == DungeonLoot.AffixHook.Enchant);
                    float before = EquipmentEnchantments.RawBonus(player, stat.Affix.Enchant);
                    var worn = Wear(enchantPiece);
                    yield return null;
                    float afterEnchant = EquipmentEnchantments.RawBonus(player, stat.Affix.Enchant);
                    TakeOff(worn);
                    Check(Mathf.Abs(afterEnchant - before - stat.Amount) < .01f, $"a worn enchantment affix adds to {stat.Affix.Enchant} ({before} -> {afterEnchant}, +{stat.Amount})");
                }
                else Check(false, "a piece with an enchantment affix");
                var nativePiece = pieces.FirstOrDefault(piece => DungeonLoot.ItemAffixes(piece).Any(a => a.Affix.Hook == DungeonLoot.AffixHook.Native && a.Affix.Enchant == EquipmentEnchantments.Kind.Resonant))
                    ?? pieces.FirstOrDefault(piece => DungeonLoot.ItemAffixes(piece).Any(a => a.Affix.Hook == DungeonLoot.AffixHook.Native));
                log("  Resonance on Tier 5 pieces: " + string.Join(", ", pieces.Where(piece => piece.Res > 0).Select(piece => $"{piece.ItemName} {piece.Res}")));
                Check(nativePiece != null, "item-stat affixes (Resonance, resists, HP, mana, AC) appear on pieces");

                // Block: find any Krakengard piece with block chance and take hits from the dummy.
                Item blockPiece = null;
                for (int fam = 0; fam < 12 && blockPiece == null; fam++)
                    for (int tr = 1; tr <= 10 && blockPiece == null; tr++)
                        for (int ent = 0; ent < 3 && blockPiece == null; ent++)
                        {
                            Item piece = null;
                            try { piece = DungeonLoot.Drop(fam, tr, ent); } catch (Exception) { }
                            if (piece != null && Slot(piece.RequiredSlot) != null && DungeonLoot.ItemAffixes(piece).Any(a => a.Affix.Hook == DungeonLoot.AffixHook.Block)) blockPiece = piece;
                        }
                var hitter = new[] { foe, second }.FirstOrDefault(c => c != null && c.Alive)
                    ?? UnityEngine.Object.FindObjectsOfType<NPC>().Select(npc => npc.GetComponent<Character>())
                        .FirstOrDefault(c => c != null && c.Alive && c.MyNPC != null && !c.MyNPC.SimPlayer && c.MyFaction != Character.Faction.Player);
                if (blockPiece != null && hitter != null)
                {
                    var worn = Wear(blockPiece);
                    yield return null;
                    float chance = DungeonLoot.BlockChance();
                    DungeonLoot.LastBlocked = 0;
                    int blocks = 0;
                    var damageMe = AccessTools.Method(typeof(Character), nameof(Character.DamageMe));
                    var args = damageMe.GetParameters();
                    for (int hit = 0; hit < 200; hit++)
                    {
                        player.CurrentHP = player.CurrentMaxHP;
                        DungeonLoot.LastBlocked = 0;
                        var values = args.Select(param => param.ParameterType == typeof(int) ? (object)40
                            : param.ParameterType == typeof(GameData.DamageType) ? GameData.DamageType.Physical
                            : param.ParameterType == typeof(Character) ? hitter
                            : param.ParameterType == typeof(bool) ? false
                            : param.ParameterType == typeof(float) ? 0f
                            : param.ParameterType.IsValueType ? Activator.CreateInstance(param.ParameterType) : null).ToArray();
                        damageMe.Invoke(caster, values);
                        if (DungeonLoot.LastBlocked > 0) blocks++;
                    }
                    player.CurrentHP = player.CurrentMaxHP;
                    TakeOff(worn);
                    log($"  Block: {blockPiece.ItemName} gives {chance:0.#}% block; {blocks}/200 hits blocked");
                    Check(chance > 0f && blocks > 0 && blocks < 200, "block chance blocks some physical hits");
                }
                else Check(false, $"block test setup (piece {blockPiece != null}, enemy {hitter != null})");

                // Signatures: one per class per dungeon tier; the Reaver's role signatures raise their arts' damage.
                var tables = new[] { "Krakengard" };
                var names = new List<string>();
                for (int tr = 1; tr <= 10; tr++)
                    for (int cls = 0; cls < DungeonLoot.SignatureClasses.Length; cls++)
                    {
                        var piece = DungeonLoot.SignaturePiece("Krakengard", tr, cls);
                        if (piece != null) names.Add(piece.ItemName);
                        if (tr == 4 && piece != null) log($"  T4 {DungeonLoot.SignatureClasses[cls]}: {piece.ItemName} [{string.Join("/", piece.Classes.Select(c => c.DisplayName))}] {piece.Lore.Split('\n').FirstOrDefault(line => line.Contains("signature"))}");
                    }
                Check(names.Count == 70 && names.Distinct().Count() == 70, $"Krakengard has a distinct signature piece per class per tier ({names.Distinct().Count()}/70)");
                // A Reaver signature on armor or jewelry (so the weapon stays the same): its role's arts hit harder, others don't.
                int reaverIndex = Array.IndexOf(DungeonLoot.SignatureClasses, "Reaver");
                var roleTitles = new (string Title, FusionGameplay.ReaverRole Role)[]
                {
                    ("Soulsower", FusionGameplay.ReaverRole.Builder), ("Detonator", FusionGameplay.ReaverRole.Detonator),
                    ("Reaper's", FusionGameplay.ReaverRole.Reaper), ("Dreadwarden", FusionGameplay.ReaverRole.Warden)
                };
                Item roleSignature = null; FusionGameplay.ReaverRole sigRole = default;
                foreach (var scene in new[] { "Krakengard", "IslandTomb", "Bonepits", "Underspine", "Elderstone" })
                    for (int tr = 1; tr <= 10 && roleSignature == null; tr++)
                    {
                        if ((tr - 1) % 3 == 0) continue;
                        var piece = DungeonLoot.SignaturePiece(scene, tr, reaverIndex);
                        var match = roleTitles.FirstOrDefault(r => piece != null && piece.ItemName.Contains(r.Title));
                        if (match.Title != null && Slot(piece.RequiredSlot) != null) { roleSignature = piece; sigRole = match.Role; }
                    }
                if (roleSignature != null)
                {
                    var damageOf = AccessTools.Method(typeof(FusionGameplay), "ReaverDamage");
                    var gameplay = AccessTools.Field(typeof(FusionGameplay), "active").GetValue(null);
                    var arts = Enum.GetValues(typeof(FusionGameplay.ReaverArt)).Cast<FusionGameplay.ReaverArt>().ToArray();
                    var inRole = arts.First(a => FusionGameplay.ReaverRoleOf(a) == sigRole);
                    var outRole = arts.First(a => FusionGameplay.ReaverRoleOf(a) != sigRole);
                    int Hit(FusionGameplay.ReaverArt art) => (int)damageOf.Invoke(gameplay, new object[] { player, art, 1000f, false });
                    int bareIn = Hit(inRole), bareOut = Hit(outRole);
                    var worn = Wear(roleSignature);
                    yield return null;
                    int signedIn = Hit(inRole), signedOut = Hit(outRole);
                    TakeOff(worn);
                    log($"  {roleSignature.ItemName} ({sigRole}): {inRole} {bareIn} -> {signedIn}; {outRole} {bareOut} -> {signedOut}");
                    Check(signedIn > bareIn && signedIn - bareIn > signedOut - bareOut, $"a Reaver signature raises its role's arts ({bareIn} -> {signedIn}) more than others ({bareOut} -> {signedOut})");
                }
                else Check(false, "Reaver signature test setup");
            }
            // Vanilla physical skills gain Strength and weapon damage on their hit.
            {
                var kick = GameData.SkillDatabase.SkillDatabase.FirstOrDefault(skill => skill != null && skill.SkillName == "Kick");
                var skillTarget = new[] { foe, second }.FirstOrDefault(c => c != null && c.Alive)
                    ?? UnityEngine.Object.FindObjectsOfType<NPC>().Select(npc => npc.GetComponent<Character>())
                        .Where(c => c != null && c.Alive && c.MyNPC != null && !c.MyNPC.SimPlayer && !c.MyNPC.MiningNode && !c.MyNPC.TreasureChest && c.Master == null && c.MyFaction != Character.Faction.Player)
                        .OrderBy(c => Vector3.Distance(c.transform.position, caster.transform.position)).FirstOrDefault();
                var user = caster.GetComponent<UseSkill>();
                if (kick != null && skillTarget != null && user != null)
                {
                    Place(skillTarget, 0f);
                    Physics.SyncTransforms();
                    yield return new WaitForSecondsRealtime(.3f);
                    skillTarget.MyStats.CurrentHP = skillTarget.MyStats.CurrentMaxHP;
                    FusionGameplay.LastSkillStrengthBonus = 0;
                    float expected = FusionGameplay.SkillStrengthBonus(player, kick);
                    int before = skillTarget.MyStats.CurrentHP;
                    AccessTools.Method(typeof(UseSkill), "DoSkillNoChecks").Invoke(user, new object[] { kick, skillTarget });
                    log($"Kick (power {kick.SkillPower}, weapon-scaled {kick.ScaleOffWeapon}, percent {kick.PercentDmg}): Strength/weapon bonus {FusionGameplay.LastSkillStrengthBonus} of {expected:0}, target lost {before - skillTarget.MyStats.CurrentHP} HP; STR {player.GetCurrentStr()}");
                    Check(expected > 0f && FusionGameplay.LastSkillStrengthBonus == Mathf.RoundToInt(expected), "Kick adds Strength and weapon damage to its hit");
                }
                else Check(false, $"Kick test setup (skill {kick != null}, target {skillTarget != null}, user {user != null})");
                foreach (var skill in GameData.SkillDatabase.SkillDatabase.Where(skill => skill != null && skill.DmgType == GameData.DamageType.Physical
                    && (skill.SkillPower > 0 || skill.PercentDmg != 0f || skill.ScaleOffWeapon)))
                    log($"SKILL {skill.SkillName}: power {skill.SkillPower} percent {skill.PercentDmg} weapon {skill.ScaleOffWeapon} area {skill.AESkill} → +{FusionGameplay.SkillStrengthBonus(player, skill):0}");
            }

            // Stances: train Aggressive to level 50 and read the game's numbers with and without the mastered copy.
            var aggressive = Resources.FindObjectsOfTypeAll<Skill>().FirstOrDefault(skill => skill != null && skill.StanceToUse != null && skill.StanceToUse.DisplayName == "Aggressive");
            Check(aggressive != null, "the Aggressive stance skill");
            if (aggressive == null) yield break;
            if (!caster.MySkills.KnownSkills.Contains(aggressive)) caster.MySkills.KnownSkills.Add(aggressive);
            player.CombatStance = aggressive.StanceToUse;
            var mastery = AccessTools.Field(gameType, "currentMastery").GetValue(game);
            string key = "skill_" + aggressive.Id;
            var progress = AccessTools.Method(mastery.GetType(), "Progress");
            var award = AccessTools.Method(mastery.GetType(), "AwardPrecise");
            int Level() { var p = progress.Invoke(mastery, new object[] { key }); return (int)p.GetType().GetField("Item1").GetValue(p); }
            int startLevel = Level();
            GameData.InCombat = true;
            for (int i = 0; i < 40; i++) { AccessTools.Method(gameType, "UpdateStanceMastery").Invoke(game, new object[] { player }); yield return new WaitForSecondsRealtime(.2f); }
            GameData.InCombat = combat;
            var after = progress.Invoke(mastery, new object[] { key });
            Check(startLevel >= 50 || Level() > startLevel || (int)after.GetType().GetField("Item2").GetValue(after) > 0, $"fighting in Aggressive earns stance XP (level {Level()}, progress {after})");
            for (int i = 0; i < 400 && Level() < 50; i++) award.Invoke(mastery, new object[] { key, 5_000_000 });
            Check(Level() >= 50, $"Aggressive mastery reaches level 50 ({Level()})");
            var sharedStance = aggressive.StanceToUse;
            AccessTools.Method(gameType, "UpdateStanceMastery").Invoke(game, new object[] { player });
            var copy = player.CombatStance;
            Check(copy != sharedStance && copy.name == sharedStance.name && Mathf.Approximately(copy.DamageMod, 1.55f) && Mathf.Approximately(copy.DamageTakenMod, 1.15f) && !copy.StopRegen,
                $"mastered Aggressive: damage {copy.DamageMod}, taken {copy.DamageTakenMod}, stops regen {copy.StopRegen}");
            Check(Mathf.Approximately(sharedStance.DamageMod, 1.4f) && Mathf.Approximately(sharedStance.DamageTakenMod, 1.4f), "the shared Aggressive asset is unchanged");
            // The game's own physical mitigation with the mastered copy against the shared asset.
            var attacker = foe.Alive ? foe.MyStats : second?.MyStats ?? foe.MyStats;
            long mastered = 0, shared = 0;
            for (int i = 0; i < 200; i++) mastered += player.MitigatePhysical(1000, 0f, attacker);
            player.CombatStance = sharedStance;
            for (int i = 0; i < 200; i++) shared += player.MitigatePhysical(1000, 0f, attacker);
            player.CombatStance = copy;
            Check(mastered < shared, $"mastered Aggressive takes less physical damage ({mastered / 200} vs {shared / 200} per 1000)");
            // Pressing the stance again toggles it off, as in the base game.
            player.ChangeStance(sharedStance);
            AccessTools.Method(gameType, "UpdateStanceMastery").Invoke(game, new object[] { player });
            Check(player.CombatStance == GameData.SkillDatabase.NormalStance, $"pressing Aggressive again returns to the normal stance ({player.CombatStance?.DisplayName})");
            player.ChangeStance(sharedStance);
            AccessTools.Method(gameType, "UpdateStanceMastery").Invoke(game, new object[] { player });
            Check(player.CombatStance != sharedStance && player.CombatStance.name == sharedStance.name, "pressing it once more takes up the mastered stance again");            var aggressiveText = (string)AccessTools.Method(gameType, "StanceMasteryText").Invoke(game, new object[] { aggressive });
            log("Aggressive mastery text: " + aggressiveText.Replace('\n', ' '));
            player.ChangeStance(GameData.SkillDatabase.NormalStance);
        }
        private static void AfterDrop(LootTable loot, Character defeated)
        {
            if (defeated != null && defeated == watched) watchedLoot = loot.ActualDrops.ToArray();
        }

        private static IEnumerator<object> Steps(Dictionary<string, string> settings, string home, Action<string> log, Harmony harmony)
        {
            string scene = settings.TryGetValue("scene", out var s) ? s : "Glowmere";
            int tier = settings.TryGetValue("tier", out var t) ? int.Parse(t) : 5;
            WorldBoss.Paused = true;
            string wantedClass = settings.TryGetValue("class", out var c) ? c : "Paladin";
            int pass = 0, fail = 0;
            void Check(bool ok, string what) { if (ok) pass++; else { fail++; log("FAIL: " + what); } }

            // Main menu, then character selection.
            float deadline = Time.realtimeSinceStartup + 60;
            MainMenu menu;
            while ((menu = UnityEngine.Object.FindObjectOfType<MainMenu>()) == null && Time.realtimeSinceStartup < deadline) yield return null;
            if (menu == null) throw new InvalidOperationException("No main menu.");
            typeof(MainMenu).GetMethod("LaunchGame", Members).Invoke(menu, null);
            CharSelectManager select;
            deadline = Time.realtimeSinceStartup + 60;
            while (((select = UnityEngine.Object.FindObjectOfType<CharSelectManager>()) == null || GameData.SaveSlots == null
                || GameData.SaveSlots.Count == 0) && Time.realtimeSinceStartup < deadline) yield return null;
            if (select == null) throw new InvalidOperationException("No character selection.");
            // Slots fill in over a few seconds; wait until one of the wanted class appears.
            deadline = Time.realtimeSinceStartup + 20f;
            do yield return new WaitForSecondsRealtime(1f);
            while (Time.realtimeSinceStartup < deadline && !GameData.SaveSlots.Any(saved => saved != null
                && string.Equals(saved.CharClass, wantedClass, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(saved.CharName)));
            int slotIndex = Enumerable.Range(0, GameData.SaveSlots.Count)
                .Where(i => GameData.SaveSlots[i] != null && !string.IsNullOrEmpty(GameData.SaveSlots[i].CharName)
                    && string.Equals(GameData.SaveSlots[i].CharClass, wantedClass, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(i => GameData.SaveSlots[i].CharLevel).DefaultIfEmpty(-1).First();
            if (slotIndex < 0) throw new InvalidOperationException("No " + wantedClass + " character in the test profile. Slots: "
                + string.Join("; ", GameData.SaveSlots.Select((saved, i) => saved == null ? $"{i}: empty" : $"{i}: {saved.CharName} {saved.CharClass} {saved.CharLevel}")));
            var area = TravelZones.Find(scene) ?? throw new InvalidOperationException("Unknown zone " + scene);
            var slot = GameData.SaveSlots[slotIndex];
            log($"Character: {slot.CharName} ({slot.CharClass} level {slot.CharLevel}) · {area.Name} · Heroic Tier {tier}");
            // The test install's mod features run for a Druid named "test" (and any Paladin); this is the test copy's save.
            if (string.Equals(wantedClass, "Druid", StringComparison.OrdinalIgnoreCase)) slot.CharName = "test";
            slot.CurScene = slot.SceneName = scene;
            slot.currentPos = area.Entrance;
            GameData.SaveSlots[slotIndex] = slot;
            typeof(CharSelectManager).GetMethod("SelectSlot", Members).Invoke(select, new object[] { slotIndex });
            typeof(CharSelectManager).GetMethod("Play", Members).Invoke(select, null);
            deadline = Time.realtimeSinceStartup + 90;
            while ((GameData.PlayerStats?.Myself == null || GameData.InCharSelect || GameData.Zoning || SceneManager.GetActiveScene().name != scene)
                && Time.realtimeSinceStartup < deadline) yield return null;
            if (SceneManager.GetActiveScene().name != scene) throw new InvalidOperationException(scene + " did not load.");
            var player = GameData.PlayerStats;
            if (string.Equals(wantedClass, "Druid", StringComparison.OrdinalIgnoreCase)) player.MyName = "test";
            var caster = player.Myself;
            caster.Invulnerable = true;
            yield return new WaitForSecondsRealtime(4f);

            // balance=1: every Druid keystone's and Paladin art's recharge and level-35 headline, then stop.
            if (settings.TryGetValue("balance", out var balanceSetting) && balanceSetting == "1")
            {
                var g = AccessTools.Field(typeof(FusionGameplay), "active").GetValue(null);
                var gt = typeof(FusionGameplay);
                var recharge = AccessTools.Method(gt, "AbilityRecharge");
                var ends = (System.Array)AccessTools.Field(gt, "EndStars").GetValue(null);
                for (int branch = 0; branch < 20; branch++)
                    for (int node = 18; node <= 19; node++)
                        log($"DRUID {branch},{node} {ReaverConstellations.KeystoneName(branch, node)} | {ends.GetValue(branch, node - 18)} | {recharge.Invoke(null, new object[] { branch, node })}s | {FusionGameplay.KeystoneHeadline(branch, node, 0, 35)}");
                var arts = (System.Array)AccessTools.Field(gt, "PaladinArts").GetValue(null);
                var describe = AccessTools.Method(gt, "PaladinDescription");
                for (int i = 0; i < arts.Length; i++)
                {
                    var info = arts.GetValue(i);
                    string text;
                    try { text = (string)describe.Invoke(g, new object[] { System.Enum.ToObject(AccessTools.Inner(gt, "PaladinArt"), i), 0, GameData.PlayerStats, null }); }
                    catch (System.Exception e) { text = "ERR " + (e.InnerException?.Message ?? e.Message); }
                    log($"PALADIN {i} {AccessTools.Field(info.GetType(), "Name").GetValue(info)} | {AccessTools.Field(info.GetType(), "Recharge").GetValue(info)}s cast {AccessTools.Field(info.GetType(), "Cast").GetValue(info)} | {text?.Replace("\n", " ¶ ")}");
                }
                log($"PLAYER level {GameData.PlayerStats.Level}");
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            // fx=1: every vanilla effect prefab, spell look and sound, and skill animation, then stop.
            if (settings.TryGetValue("fx", out var fxSetting) && fxSetting == "1")
            {
                {
                    var probe = ScriptableObject.CreateInstance<Spell>();
                    probe.Id = probe.name = probe.SpellName = "ar_probe";
                    probe.Type = Spell.SpellType.Beneficial;
                    probe.SpellDurationInTicks = 10;
                    probe.StatusEffectMessageOnPlayer = probe.StatusEffectMessageOnNPC = "";
                    var me = GameData.PlayerStats;
                    me.AddStatusEffect(probe, true, 0, me.Myself, 10f);
                    StatusEffect Probe() => me.StatusEffects.FirstOrDefault(s => s != null && s.Effect == probe);
                    log($"PROBE start {Probe()?.Duration}");
                    float t0 = Time.time;
                    while (Time.time - t0 < 7.5f) { yield return null; }
                    log($"PROBE after {Time.time - t0:0.00}s {Probe()?.Duration}");
                }
                var effects = GameData.EffectDB.SpellEffects;
                for (int i = 0; i < effects.Count; i++) log($"FX {i} {(effects[i] ? effects[i].name : "-")}");
                string Fx(int index) => index >= 0 && index < effects.Count && effects[index] ? effects[index].name : "-";
                foreach (var spell in GameData.SpellDatabase.SpellDatabase.Where(spell => spell != null && !string.IsNullOrEmpty(spell.Id) && char.IsDigit(spell.Id[0])))
                    log($"SPELLFX {spell.SpellName} | {spell.Id} | {spell.Type} {spell.MyDamageType} | charge {Fx(spell.SpellChargeFXIndex)} | resolve {Fx(spell.SpellResolveFXIndex)} | sounds {(spell.ChargeSound ? spell.ChargeSound.name : "-")} / {(spell.CompleteSound ? spell.CompleteSound.name : "-")} | users {string.Join(",", spell.UsedBy?.Where(c => c != null).Select(c => c.ClassName) ?? new string[0])}");
                foreach (var skill in GameData.SkillDatabase.SkillDatabase.Where(skill => skill != null))
                {
                    var extras = typeof(Skill).GetFields(BindingFlags.Instance | BindingFlags.Public)
                        .Where(field => typeof(UnityEngine.Object).IsAssignableFrom(field.FieldType) && field.FieldType != typeof(Sprite))
                        .Select(field => (field.Name, Value: field.GetValue(skill) as UnityEngine.Object)).Where(pair => pair.Value)
                        .Select(pair => $"{pair.Name}={pair.Value.name}");
                    log($"SKILLFX {skill.SkillName} | anim {skill.SkillAnimName} | {string.Join(" ", extras)}");
                }
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            // tiers=1: the Druid's and the Paladin's own spell tiers, then stop.
            if (settings.TryGetValue("tiers", out var tiersSetting) && tiersSetting == "1")
            {
                foreach (var step in NativeTierSteps(player, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            // items=1: names and icons of every tiered piece, then stop.
            if (settings.TryGetValue("items", out var itemSetting) && itemSetting == "1")
            {
                foreach (var step in FusionRankTest.ResistSteps(player, log, Check)) yield return step;
                var audit = DungeonLoot.WriteItemAudit(Path.Combine(home, "ascendant-item-audit"));
                Check(audit.Numbered == 0, $"no tiered item has a number in its name ({audit.Numbered})");
                Check(audit.Repeated == 0, $"no two tiered items of a dungeon share a name ({audit.Repeated})");
                Check(audit.Alike == 0, $"items of one kind have icons of their own ({audit.Alike} pairs too alike)");
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            // pets=1: pet gear on a real summoned pet, then stop.
            if (settings.TryGetValue("pets", out var petSetting) && petSetting == "1")
            {
                foreach (var step in PetGearTest.Steps(player, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            // reaver=1: the Reaver's own spell tiers and stance mastery, then stop.
            if (settings.TryGetValue("reaver", out var reaverSetting) && reaverSetting == "1")
            {
                foreach (var step in ReaverSteps(player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            // curses=1: every curse on a real elite, and the contract page with their texts, then stop.
            if (settings.TryGetValue("curses", out var curseSetting) && curseSetting == "1")
            {
                foreach (var step in CurseTest.Steps(scene, player, home, harmony, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            // spellxp=1: which spells and keystones earn spell XP when really cast, then stop.
            if (settings.TryGetValue("spellxp", out var experienceSetting) && experienceSetting == "1")
            {
                foreach (var step in FusionGameplay.SpellExperienceSteps(player, scene, log, Check, harmony)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            // orbs=1: the orb, Sunder and Eclipse rules with real casts, then stop.
            if (settings.TryGetValue("orbs", out var orbRules) && orbRules == "1")
            {
                foreach (var step in FusionGameplay.OrbRuleSteps(player, scene, home, harmony, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            // orbs=rotation: damage, healing and mana of a one-handed and a two-handed Paladin rotation, then stop.
            if (settings.TryGetValue("orbs", out var orbSetting) && orbSetting == "rotation")
            {
                foreach (var step in FusionGameplay.OrbRotationSteps(player, scene, harmony, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            // spells=1: every spell of this class and anything named a stance, then stop.
            if (settings.TryGetValue("spells", out var spellSetting) && spellSetting == "1")
            {
                foreach (var spell in GameData.SpellDatabase.SpellDatabase.Where(spell => spell != null
                    && (settings.TryGetValue("spellclass", out var spellClass) ? spell.UsedBy?.Any(used => used != null && string.Equals(used.ClassName, spellClass, StringComparison.OrdinalIgnoreCase)) == true
                        : SpellConstellations.IsForClass(spell, player.CharacterClass) || spell.SpellName.IndexOf("stance", StringComparison.OrdinalIgnoreCase) >= 0)))
                {
                    var route = SpellConstellations.For(spell);
                    log($"SPELL {spell.SpellName} | id {spell.Id} | {spell.Type} {spell.MyDamageType} line {spell.Line} | lvl {spell.RequiredLevel} | dmg {spell.TargetDamage} heal {spell.TargetHealing} mana {spell.ManaCost} cd {spell.Cooldown} dur {spell.SpellDurationInTicks} | status {spell.StatusEffectToApply?.SpellName} | route {route.Branch}/{route.Node} {route.Nature} | {spell.SpellDesc?.Replace('\n', ' ')}");
                }
                foreach (var thing in Resources.FindObjectsOfTypeAll<ScriptableObject>().Where(o => o != null && o.name.IndexOf("stance", StringComparison.OrdinalIgnoreCase) >= 0))
                    log($"STANCE OBJECT {thing.GetType().Name} {thing.name}");
                foreach (var skill in Resources.FindObjectsOfTypeAll<Skill>().Where(skill => skill != null && skill.StanceToUse != null))
                {
                    var stance = skill.StanceToUse;
                    log($"STANCE {skill.SkillName} id {skill.Id} cd {skill.Cooldown} type {skill.TypeOfSkill} reaver {skill.ReaverRequiredLevel} duelist {skill.DuelistRequiredLevel} paladin {skill.PaladinRequiredLevel} | {stance.DisplayName}: hp {stance.MaxHPMod} dmg {stance.DamageMod} proc {stance.ProcRateMod} taken {stance.DamageTakenMod} selfAtk {stance.SelfDamagePerAttack} aggro {stance.AggroGenMod} spell {stance.SpellDamageMod} selfCast {stance.SelfDamagePerCast} steal {stance.LifestealAmount} reso {stance.ResonanceAmount} noRegen {stance.StopRegen} | {stance.StanceDesc?.Replace('\n', ' ')}");
                }
                log($"Current stance: {player.CombatStance?.DisplayName}");
                log("RESULT: 0 passed, 0 failed");
                yield break;
            }
            // icons=1: no two abilities of the class look the same.
            if (settings.TryGetValue("icons", out var iconSetting) && iconSetting == "1")
            {
                yield return new WaitForSecondsRealtime(2f);
                AbilityIcons.CheckForTest(home, log, Check);
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            // guide=1: screenshots of the Grand Atlas toolbar and every class guide page, then stop.
            if (settings.TryGetValue("guide", out var guideSetting) && guideSetting == "1")
            {
                var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
                var type = typeof(AscendantRealmsPlugin);
                AccessTools.Field(type, "open").SetValue(plugin, true);
                yield return new WaitForSecondsRealtime(2f);
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-guide-{wantedClass}-map.png"));
                yield return new WaitForSecondsRealtime(1f);
                FusionGameplay.BoonLearnForTest();
                AccessTools.Method(type, "OpenClassGuide").Invoke(plugin, null);
                var which = AccessTools.Field(type, "guideClass");
                foreach (var value in Enum.GetValues(which.FieldType))
                {
                    which.SetValue(plugin, value);
                    AccessTools.Field(type, "comboSheet").SetValue(plugin, true);
                    AccessTools.Field(type, "classGuideScroll").SetValue(plugin, Vector2.zero);
                    yield return new WaitForSecondsRealtime(1f);
                    ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-guide-{wantedClass}-{value}-combos.png"));
                    yield return new WaitForSecondsRealtime(1f);
                    AccessTools.Field(type, "comboSheet").SetValue(plugin, false);
                    AccessTools.Field(type, "classGuideScroll").SetValue(plugin, Vector2.zero);
                    yield return new WaitForSecondsRealtime(1f);
                    ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-guide-{wantedClass}-{value}.png"));
                    yield return new WaitForSecondsRealtime(1f);
                    AccessTools.Field(type, "classGuideScroll").SetValue(plugin, new Vector2(0, 600));
                    yield return new WaitForSecondsRealtime(1f);
                    ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-guide-{wantedClass}-{value}-2.png"));
                    yield return new WaitForSecondsRealtime(1f);
                }
                log("RESULT: 0 passed, 0 failed");
                yield break;
            }

            // Heroic Tier.
            TierLadder.TestOpen = true;
            var progression = HeroicProgression.Connect(out string status);
            if (progression == null || !progression.EnsureProfile(player)) throw new InvalidOperationException("Heroic progression unavailable: " + status);
            if (progression.Difficulty != tier && !progression.ChangeTier(player, tier) || HeroicRewards.ActiveTier != tier)
                throw new InvalidOperationException("Could not set Heroic Tier " + tier);
            // An earlier test may have left level sync on, which changes what outgrown dungeons drop.
            if (LevelSync.On) { GameData.InCombat = false; LevelSync.Set(false); log($"Level sync was on: now {LevelSync.On}"); }
            log($"Heroic Tier {HeroicRewards.ActiveTier} active");
            yield return new WaitForSecondsRealtime(2f);

            // looks=1: themed gear on the body, its size and glow. See GearLooksTest.cs.
            if (settings.ContainsKey("looks"))
            {
                foreach (var step in DungeonLoot.CheckLooks(player, log, Check)) yield return step;
                foreach (var step in DungeonLoot.CheckCoopLooks(player, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            // contracts=1: a reward for every slot, a full claim, the seal shop and screenshots of the board, then stop.
            if (settings.TryGetValue("contracts", out var contractSetting) && contractSetting == "1")
            {
                foreach (var step in FusionRankTest.Steps(scene, player, log, Check)) yield return step;
                foreach (var step in ContractSteps(scene, tier, wantedClass, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // map=1: pictures of the Ascension map with nothing, some and all of a constellation owned, then stop.
            if (settings.TryGetValue("map", out var mapSetting) && mapSetting == "1")
            {
                var atlasPlugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
                bool Some(int id, int i) => id == 0 || id == 3 && GrandAtlas.Step(i) <= 4 || id == 6 && GrandAtlas.Step(i) <= 2 || id == 1 && GrandAtlas.Step(i) <= 6;
                foreach (var (shot, shown) in new[] { ("map", -1), ("branch", 1), ("branch-new", 9) })
                {
                    atlasPlugin.ShowMapForTest(shown, Some);
                    yield return new WaitForSecondsRealtime(1f);
                    ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-{shot}.png"));
                    yield return new WaitForSecondsRealtime(.6f);
                }
                atlasPlugin.ShowMapForTest(-1, null);
                Check(true, "map pictures taken");
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // tooltips=1: every line of every item's text shows, and hotbar text closes when the mouse leaves, then stop.
            if (settings.TryGetValue("tooltips", out var tooltipSetting) && tooltipSetting == "1")
            {
                foreach (var step in TooltipTest.Steps(scene, tier, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // classgear=1: what each class alone can wear, in the game's own items and in tiered gear, then stop.
            if (settings.TryGetValue("classgear", out var classSetting) && classSetting == "1")
            {
                foreach (var step in ClassGearTest.Steps(log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // loot=1: drop quality, glows, elites, the combined loot window and coloured descriptions, then stop.
            if (settings.TryGetValue("loot", out var lootSetting) && lootSetting == "1")
            {
                foreach (var step in LootTest.Steps(scene, tier, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // impact=1, in a dungeon: how much drops, what glows, breaking gear down, trophies and the chest's choice, then stop.
            if (settings.TryGetValue("impact", out var impactSetting) && impactSetting == "1")
            {
                foreach (var step in LootImpactTest.Steps(scene, tier, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // levelling=1: levelling gear, champions and the boss moves of this tier, then stop.
            if (settings.TryGetValue("levelling", out var levellingSetting) && levellingSetting == "1")
            {
                foreach (var step in LevellingTest.Steps(scene, tier, player, home, harmony, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // journal=1: the zone journal, this zone's secret boss and every relic, then stop.
            if (settings.TryGetValue("ladder", out var ladderSetting) && ladderSetting == "1")
            {
                foreach (var step in TierLadderTest.Steps(tier, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            if (settings.TryGetValue("hotbar", out var hotbarSetting) && ((HotbarTest.SkillsOnly = hotbarSetting == "skills") || hotbarSetting == "1"))
            {
                foreach (var step in HotbarTest.Steps(scene, tier, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            if (settings.TryGetValue("openhealth", out var openHealth) && openHealth == "1")
            {
                foreach (var step in OpenWorldHealth.CheckForTest(scene, tier, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // openworld=1: packs, wind-ups, the stronghold and the nemesis. combos=1: the combos of this class.
            if (settings.TryGetValue("openworld", out var openWorld))
            {
                foreach (var step in OpenWorldTest.Steps(openWorld, scene, tier, player, home, harmony, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            if (settings.ContainsKey("oath"))
            {
                foreach (var step in FusionGameplay.MoonlitOathSteps(player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            if (settings.ContainsKey("auction"))
            {
                foreach (var step in DungeonAuction.Steps(player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            if (settings.ContainsKey("builds"))
            {
                foreach (var step in SavedBuildsTest.Steps(scene, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            if (settings.TryGetValue("bosslinks", out var linksSetting))
            {
                foreach (var step in BossLinksTest.Steps(linksSetting, scene, tier, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            if (settings.TryGetValue("bossmap", out var bossMapSetting) && bossMapSetting == "1")
            {
                foreach (var step in OpenWorldTest.BossMap(scene, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            if (settings.TryGetValue("forms", out var formsSetting) && formsSetting == "1")
            {
                foreach (var step in SpellFormsTest.Steps(scene, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            if (settings.TryGetValue("combos", out var combosSetting) && combosSetting == "1")
            {
                foreach (var step in OpenWorldTest.Combos(player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            if (settings.TryGetValue("arealoot", out var areaLootSetting) && areaLootSetting == "1")
            {
                foreach (var step in AreaLootTest.Steps(scene, tier, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            if (settings.TryGetValue("vitals", out var vitalsSetting) && vitalsSetting == "1")
            {
                foreach (var step in VitalsTest.Steps(scene, tier, player, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            if (settings.TryGetValue("gear", out var gearSetting) && gearSetting == "1")
            {
                foreach (var step in GearTest.Steps(scene, tier, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            if (settings.TryGetValue("runs", out var runsSetting) && (runsSetting == "1" || runsSetting == "rush"))
            {
                foreach (var step in DungeonRunsTest.Steps(scene, tier, player, home, log, Check, runsSetting == "rush")) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            if (settings.TryGetValue("trials", out var trialsSetting) && trialsSetting == "1")
            {
                foreach (var step in DungeonTrialsTest.Steps(scene, tier, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            if (settings.TryGetValue("sync", out var syncSetting) && syncSetting == "1")
            {
                foreach (var step in LevelSyncTest.Steps(scene, tier, player, home, harmony, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // power=1: the character of the save against enemies of its own level. See PowerTest.cs.
            if (settings.ContainsKey("power") || settings.ContainsKey("pace"))
            {
                foreach (var step in settings.ContainsKey("pace") ? PowerTest.Pace(scene, player, harmony, log, Check) : PowerTest.Steps(scene, player, harmony, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // tiertrial=1, on Tiers 1 to 9: the trial of the tier. rebirth=1: a whole rebirth, which leaves the character at level 1.
            if (settings.ContainsKey("tiertrial") || settings.ContainsKey("rebirth") || settings.ContainsKey("dungeonclear"))
            {
                foreach (var step in settings.ContainsKey("dungeonclear") ? RebirthTest.Clear(scene, tier, player, log, Check) : settings.ContainsKey("rebirth") ? RebirthTest.Life(scene, player, home, log, Check) : RebirthTest.Trial(tier, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // story=1: in a dungeon its page and envoy, outdoors a meeting with the King, on Tier 10 the last fight, then stop.
            if (settings.ContainsKey("story"))
            {
                foreach (var step in StoryTest.Steps(scene, tier, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // worlds=1, in a dungeon on a Heroic Tier: the host of the tier: its layout, passages and squads (worlds=2: layout and passages only), then stop.
            if (settings.ContainsKey("worlds"))
            {
                foreach (var step in TierWorldTest.Steps(scene, tier, player, home, harmony, log, Check, settings["worlds"] == "2")) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // boons=1, in a dungeon: every boss boon, then stop.
            if (settings.TryGetValue("boons", out var boonSetting) && boonSetting == "1")
            {
                foreach (var step in BoonTest.Steps(scene, tier, player, home, harmony, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // maps=1, in a dungeon: dungeon maps from the drop to the chest, then stop.
            if (settings.TryGetValue("maps", out var mapsSetting) && mapsSetting == "1")
            {
                foreach (var step in MapTest.Steps(scene, tier, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // raidsets=1, on a Heroic Tier: raid sets, relics and marks, then stop.
            if (settings.ContainsKey("raidsets"))
            {
                foreach (var step in RaidSetTest.Steps(scene, tier, player, home, harmony, settings["raidsets"], log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            // raidgear=1, in a raid: what it asks of one player and what its bosses leave, then stop.
            if (settings.ContainsKey("raidgear"))
            {
                foreach (var step in DungeonLoot.CheckRaidGear(scene, tier, player, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            // raids=1, in a raid: its champions and vows, then stop.
            if (settings.TryGetValue("raids", out var raidSetting) && raidSetting == "1")
            {
                foreach (var step in RaidTest.Steps(scene, tier, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            if (settings.TryGetValue("journal", out var journalSetting) && journalSetting == "1")
            {
                foreach (var step in JournalTest.Steps(scene, tier, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // world=1: zone events outdoors, the day's twists in a dungeon, then stop.
            if (settings.TryGetValue("bossfx", out var bossSetting) && bossSetting == "1")
            {
                foreach (var step in BossLooksTest.Steps(scene, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            if (settings.TryGetValue("worldfx", out var showSetting))
            {
                foreach (var step in WorldBossTest.Moves(scene, home, showSetting == "2" ? 2 : 1, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            if (settings.TryGetValue("resist", out var resistSetting) && resistSetting == "1")
            {
                foreach (var step in ResistTest.Steps(player, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            if (settings.TryGetValue("worldboss", out var giantSetting) && giantSetting == "1")
            {
                foreach (var step in WorldBossTest.Steps(scene, tier, player, home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            if (settings.TryGetValue("halloween", out var halloweenSetting) && halloweenSetting == "1")
            {
                foreach (var step in HalloweenTest.Steps(home, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            if (settings.TryGetValue("world", out var worldSetting) && worldSetting == "1")
            {
                foreach (var step in WorldTest.Steps(scene, tier, player, home, harmony, log, Check)) yield return step;
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }

            // Watch every death roll after the mod has prepared it.
            harmony.Patch(AccessTools.DeclaredMethod(typeof(FusionGameplay), "PrepareKeystoneDrop"),
                postfix: new HarmonyMethod(typeof(LiveDropTest), nameof(AfterDrop)));
            var savedCorpse = AccessTools.Field(typeof(Character), "savedCorpse");
            var enemies = UnityEngine.Object.FindObjectsOfType<NPC>()
                .Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc) && npc.GetComponent<Character>() is Character alive
                    && alive.Alive && alive.MyStats != null && alive.MyStats.CurrentHP > 0)
                .OrderByDescending(npc => DungeonClear.Boss(npc, scene)).ThenBy(npc => Vector3.Distance(npc.transform.position, caster.transform.position))
                .ToArray();
            log($"Roster: {enemies.Length} monsters, {enemies.Count(npc => DungeonClear.Boss(npc, scene))} bosses ("
                + string.Join(", ", enemies.Where(npc => DungeonClear.Boss(npc, scene)).GroupBy(DungeonClear.BossName).Select(group => $"{group.Key} ×{group.Count()}"))
                + $"); trash with vanilla gear in their pools: {enemies.Count(npc => !DungeonClear.Boss(npc, scene) && DungeonLoot.Sources(npc.GetComponent<LootTable>()).Length > 0)}");
            // Enemies with boss experience, with how many spawn points or placements can produce each.
            log("Boss experience: " + string.Join(", ", enemies.Where(npc => npc.GetComponent<Character>().BossXp > 1f).GroupBy(DungeonClear.BossName)
                .Select(group => $"{group.Key} ×{group.Count()} ({DungeonClear.Placements(group.First(), scene)} placements, {(DungeonClear.Boss(group.First(), scene) ? "boss" : "trash")})")));
            if (settings.TryGetValue("discover", out var discover) && discover == "1")
            {
                // What drives this scene: its scripted components, trigger volumes and the enemies present.
                var behaviours = UnityEngine.Object.FindObjectsOfType<MonoBehaviour>(true).Where(b => b != null && b.gameObject.scene.name == scene
                    && b.GetType().Assembly.GetName().Name == "Assembly-CSharp").ToArray();
                log("Scene scripts: " + string.Join(", ", behaviours.GroupBy(b => b.GetType().Name).OrderBy(g => g.Key)
                    .Where(g => g.Key.IndexOf("Spawn", StringComparison.Ordinal) >= 0 || g.Key.IndexOf("Event", StringComparison.Ordinal) >= 0
                        || g.Key.IndexOf("Portal", StringComparison.Ordinal) >= 0 || g.Key.IndexOf("Trigger", StringComparison.Ordinal) >= 0
                        || g.Key.IndexOf("Fight", StringComparison.Ordinal) >= 0 || g.Key.IndexOf("Statue", StringComparison.Ordinal) >= 0
                        || g.Key.IndexOf("Boss", StringComparison.Ordinal) >= 0 || g.Key.IndexOf("Quest", StringComparison.Ordinal) >= 0)
                    .Select(g => $"{g.Key} ×{g.Count()} ({g.Count(b => b.isActiveAndEnabled)} active)")));
                foreach (var trigger in UnityEngine.Object.FindObjectsOfType<Collider>(true).Where(col => col.isTrigger && col.gameObject.scene.name == scene))
                {
                    var kinds = trigger.GetComponents<MonoBehaviour>().Where(b => b != null).Select(b => b.GetType().Name).ToArray();
                    if (kinds.Length == 0 || kinds.All(k => k == "NPC" || k == "Character" || k == "Stats" || k.StartsWith("Sim", StringComparison.Ordinal))) continue;
                    log($"  trigger {trigger.name} [{string.Join(",", kinds)}] active={trigger.gameObject.activeInHierarchy} at {trigger.bounds.center}");
                }
                string PathOf(Transform at) { string text = at.name; for (var up = at.parent; up != null; up = up.parent) text = up.name + (up.gameObject.activeSelf ? "" : "(OFF)") + "/" + text; return text; }
                foreach (var line in UnityEngine.Object.FindObjectsOfType<Zoneline>(true).Where(one => one.gameObject.scene.name == scene))
                {
                    var route = new UnityEngine.AI.NavMeshPath();
                    bool ground = UnityEngine.AI.NavMesh.SamplePosition(line.transform.position, out var near, 12f, -1);
                    bool from = UnityEngine.AI.NavMesh.SamplePosition(GameData.PlayerControl.transform.position, out var start, 12f, -1);
                    if (ground && from) UnityEngine.AI.NavMesh.CalculatePath(start.position, near.position, -1, route);
                    log($"  exit {PathOf(line.transform)} -> {line.DestinationZone} at {line.LandingPosition} active={line.gameObject.activeInHierarchy} collider={line.GetComponent<Collider>()?.enabled} way={(ground && from ? route.status.ToString() : "no ground")} at {line.transform.position} "
                        + string.Join(" ", AccessTools.GetDeclaredFields(typeof(Zoneline)).Where(field => field.FieldType == typeof(bool) || field.FieldType == typeof(string) || field.FieldType == typeof(int) || field.FieldType == typeof(Item) || field.FieldType == typeof(Quest)).Select(field => field.Name + "=" + field.GetValue(line))));
                    foreach (var solid in Physics.OverlapSphere(line.transform.position, 9f).Where(one => !one.isTrigger && one.GetComponentInParent<Character>() == null).Take(14))
                        log($"      near: {PathOf(solid.transform)} [{string.Join(",", solid.GetComponents<MonoBehaviour>().Where(one => one != null).Select(one => one.GetType().Name))}]");
                }
                foreach (var off in UnityEngine.Object.FindObjectsOfType<Transform>(true).Where(one => one.gameObject.scene.name == scene && !one.gameObject.activeSelf && (one.parent == null || one.parent.gameObject.activeInHierarchy) && one.GetComponentInParent<Character>() == null && one.GetComponentInParent<Canvas>() == null).Take(60))
                    log($"  off: {PathOf(off)} at {off.position} children={off.childCount} [{string.Join(",", off.GetComponents<MonoBehaviour>().Where(one => one != null).Select(one => one.GetType().Name))}]");
                foreach (var special in UnityEngine.Object.FindObjectsOfType<Transform>(true).Where(one => one.gameObject.scene.name == scene && (one.name == "HALLOWEEN EVENT" || one.name == "NEW PORTAL" || one.name == "ToShivering")))
                    log($"  special: {PathOf(special)} on={special.gameObject.activeInHierarchy} at {special.position}: " + string.Join(", ", special.Cast<Transform>().Take(40).Select(child => child.name + (child.gameObject.activeSelf ? "" : "(OFF)"))));
                foreach (var door in behaviours.Where(one => one.GetType().Name.IndexOf("Door", StringComparison.OrdinalIgnoreCase) >= 0 || one.GetType().Name.IndexOf("Lock", StringComparison.OrdinalIgnoreCase) >= 0 || one.GetType().Name.IndexOf("Gate", StringComparison.OrdinalIgnoreCase) >= 0))
                    log($"  door {PathOf(door.transform)} [{door.GetType().Name}] active={door.isActiveAndEnabled} at {door.transform.position} " + string.Join(" ", AccessTools.GetDeclaredFields(door.GetType()).Where(field => !field.IsStatic).Take(14).Select(field => field.Name + "=" + field.GetValue(door))));
                foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>(true).Where(n => n.gameObject.scene.name == scene))
                {
                    var who = npc.GetComponent<Character>();
                    log($"  npc {DungeonClear.BossName(npc)} active={npc.gameObject.activeInHierarchy} combatant={DungeonClear.Combatant(npc)} faction={who?.MyFaction} "
                        + $"invulnerable={who?.Invulnerable} [{string.Join(",", npc.GetComponents<MonoBehaviour>().Where(b => b != null).Select(b => b.GetType().Name))}]");
                }
                foreach (var spawn in SpawnPointManager.SpawnPointsInScene.Where(sp => sp != null && sp.gameObject.scene.name == scene))
                    log($"  spawn {spawn.name} enabled={spawn.isActiveAndEnabled} canSpawn={spawn.canSpawn} quest={(spawn.SpawnUponQuestComplete != null ? spawn.SpawnUponQuestComplete.DBName : "-")} "
                        + "spawns=" + string.Join("/", (spawn.CommonSpawns ?? new List<GameObject>()).Concat(spawn.RareSpawns ?? new List<GameObject>()).Where(p => p != null).Select(p => p.name).Distinct()));
                log($"RESULT: {pass} passed, {fail} failed");
                yield break;
            }
            if (settings.TryGetValue("scan", out var curve) && curve == "1")
                foreach (var group in enemies.Where(npc => !DungeonClear.Boss(npc, scene) && !Champions.IsChampion(npc.GetComponent<Character>())).GroupBy(npc => npc.GetComponent<Stats>().Level).OrderBy(group => group.Key))
                {
                    int Median(IEnumerable<int> values) { var sorted = values.OrderBy(value => value).ToArray(); return sorted[sorted.Length / 2]; }
                    log($"CURVE {scene} L{group.Key} n{group.Count()} hp {Median(group.Select(npc => npc.GetComponent<Stats>().CurrentMaxHP))} xp {Median(group.Select(npc => (int)AccessTools.Field(typeof(Character), "xp").GetValue(npc.GetComponent<Character>())))} hits {Median(group.Select(npc => npc.BaseAtkDmg))} mult {group.Average(npc => (float)AccessTools.Field(typeof(NPC), "DamageMult").GetValue(npc)):0.00}");
                }
            if (settings.TryGetValue("scan", out var scanOnly) && scanOnly == "1") { log($"RESULT: {pass} passed, {fail} failed"); yield break; }
            int kills = 0, bossKills = 0, attunedDrops = 0, trashKills = 0, trashTiered = 0;
            // events=1: start the scene's scripted events (quest-gated spawns, spawn triggers, waves) and keep killing what they bring.
            bool events = settings.TryGetValue("events", out var eventSetting) && eventSetting == "1";
            if (events) foreach (var step in StartEvents(scene, caster, log)) yield return step;
            var seen = new HashSet<NPC>();
            var allBosses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            float eventEnd = Time.realtimeSinceStartup + 600f, quietSince = Time.realtimeSinceStartup;
            NPC[] Fresh() => LivingEnemies(scene, caster).Where(found => !seen.Contains(found)).ToArray();
            var wave = events ? Fresh() : enemies;
            while (true)
            {
                if (wave.Length == 0)
                {
                    bool waiting = events && Time.realtimeSinceStartup < eventEnd
                        && (Time.realtimeSinceStartup - quietSince < 40f || WavesRunning(scene) && Time.realtimeSinceStartup - quietSince < 240f);
                    if (!waiting) break;
                    yield return new WaitForSecondsRealtime(1f);
                    wave = Fresh();
                    if (wave.Length > 0) log($"  {wave.Length} more enemies appeared");
                    continue;
                }
            foreach (var npc in wave)
            {
                seen.Add(npc);
                if (npc != null && DungeonClear.Boss(npc, scene)) allBosses.Add(DungeonClear.BossName(npc));
                var enemy = npc != null ? npc.GetComponent<Character>() : null;
                if (enemy == null || !enemy.Alive) continue;
                bool boss = DungeonClear.Boss(npc, scene);
                string name = DungeonClear.BossName(npc);
                if (NavMesh.SamplePosition(enemy.transform.position + 3f * Vector3.forward, out var stand, 6f, NavMesh.AllAreas))
                    caster.transform.position = stand.position + .2f * Vector3.up;
                Physics.SyncTransforms();
                GameData.PlayerControl.CurrentTarget = enemy;
                watched = enemy;
                watchedLoot = null;
                // Magic first; physical and poison for enemies that ward themselves against one kind. Wards can last a few seconds.
                var kinds = new[] { GameData.DamageType.Magic, GameData.DamageType.Physical, GameData.DamageType.Poison };
                deadline = Time.realtimeSinceStartup + 12f;
                for (int attempt = 0; enemy.Alive && Time.realtimeSinceStartup < deadline; attempt++)
                {
                    var kind = kinds[attempt % kinds.Length];
                    int amount = enemy.MyStats.CurrentMaxHP * 10;
                    try
                    {
                        if (kind == GameData.DamageType.Physical) enemy.DamageMe(amount, true, kind, caster, false, false, 0);
                        else enemy.MagicDamageMe(amount, true, kind, caster, 0f, 0);
                    }
                    catch (Exception exception)
                    {
                        log($"  {name}: {kind} damage threw {exception.GetType().Name}: {exception.Message}");
                        if (attempt >= 2) break;
                    }
                    yield return attempt < 6 ? null : (object)new WaitForSecondsRealtime(.5f);
                }
                if (enemy.Alive) log($"  {name} still alive at {enemy.MyStats.CurrentHP}/{enemy.MyStats.CurrentMaxHP} HP, invulnerable={enemy.Invulnerable}");
                deadline = Time.realtimeSinceStartup + 4f;
                while (watchedLoot == null && Time.realtimeSinceStartup < deadline) yield return null;
                if (enemy.Alive || watchedLoot == null)
                {
                    log($"  skipped {name}: {(enemy.Alive ? "did not die" : "no death roll seen")}");
                    continue;
                }
                kills++;
                if (!DungeonLoot.InLootGroup(npc.GetComponent<LootTable>()))
                {
                    log($"  {name}: not part of this dungeon's loot tables (keeps its vanilla loot)");
                    yield return null;
                    continue;
                }
                var corpse = savedCorpse.GetValue(enemy);
                var onCorpse = corpse == null ? watchedLoot
                    : ((IEnumerable<Item>)AccessTools.Field(corpse.GetType(), "Loot").GetValue(corpse)).Where(item => item != null).ToArray();
                var result = DungeonLoot.LiveCheck(npc.GetComponent<LootTable>(), onCorpse, tier, boss, Check);
                if (boss) { bossKills++; attunedDrops += result.Attuned; }
                else { trashKills++; trashTiered += result.Tiered; }
                log($"  {(boss ? "BOSS " : "")}{name}: " + (onCorpse.Length == 0 ? "nothing" : string.Join(", ", onCorpse.Select(item => item.ItemName))));
                yield return null;
            }
                quietSince = Time.realtimeSinceStartup;
                wave = Fresh();
            }
            watched = null;
            if (events) log("Bosses met: " + string.Join(", ", allBosses));
            log($"Kills: {kills} ({bossKills} bosses, {trashKills} trash) · attuned pieces from bosses: {attunedDrops} · tiered trash drops: {trashTiered}");
            int rosterBosses = allBosses.Count;
            if (seen.Count == 0) log("No monsters were present.");
            Check(rosterBosses == 0 || bossKills > 0, "killed at least one boss");
            Check(trashKills < 40 || trashTiered > 0, $"trash dropped tiered loot ({trashTiered} of {trashKills} kills)");

            // Empowered weapon: equip one, check the glow and bonuses, take a screenshot.
            foreach (var step in CheckGlow(scene, caster, home, log, Check)) yield return step;
            log($"RESULT: {pass} passed, {fail} failed");
        }

        private static NPC[] LivingEnemies(string scene, Character caster) => UnityEngine.Object.FindObjectsOfType<NPC>()
            .Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc) && npc.GetComponent<Character>() is Character alive
                && alive.Alive && alive.MyStats != null && alive.MyStats.CurrentHP > 0)
            .OrderByDescending(npc => DungeonClear.Boss(npc, scene)).ThenBy(npc => Vector3.Distance(npc.transform.position, caster.transform.position))
            .ToArray();

        private static bool WavesRunning(string scene) => UnityEngine.Object.FindObjectsOfType<WaveEvent>()
            .Any(wave => wave.gameObject.scene.name == scene && wave.IntroDone && !wave.Done);

        // Starts what a player would: completes the quests that gate spawns, walks into spawn and wave triggers, and wakes
        // every spawn point that is now on.
        private static IEnumerable<object> StartEvents(string scene, Character caster, Action<string> log)
        {
            foreach (var listener in UnityEngine.Object.FindObjectsOfType<QuestSpawnListener>(true).Where(found => found.gameObject.scene.name == scene))
            {
                var enable = (listener.EnableOnQuestComplete ?? new List<GameObject>()).Where(target => target != null).ToArray();
                foreach (var target in enable) target.SetActive(true);
                log($"Event: quest {(listener.Quest != null ? listener.Quest.QuestName : "?")} treated as complete, {enable.Length} objects enabled");
            }
            yield return new WaitForSecondsRealtime(1f);
            // Morph triggers open the next part of a zone and can switch on further triggers, so follow the chain.
            var entered = new HashSet<Collider>();
            for (int round = 0; round < 8; round++)
            {
            var triggers = UnityEngine.Object.FindObjectsOfType<Collider>().Where(col => col != null && col.isTrigger && col.gameObject.scene.name == scene
                && !entered.Contains(col) && (col.GetComponent<WaveEventTrigger>() != null || col.GetComponent<SpawnPointTrigger>() != null
                    || col.GetComponent<MorphTrigger>() != null)).ToArray();
            if (triggers.Length == 0) break;
            foreach (var trigger in triggers)
            {
                if (trigger == null) continue;
                entered.Add(trigger);
                string label = $"{trigger.name} [{string.Join(",", trigger.GetComponents<MonoBehaviour>().Select(script => script.GetType().Name))}]";
                var scripts = trigger.GetComponents<MonoBehaviour>();
                var spot = trigger.bounds.center;
                caster.transform.position = NavMesh.SamplePosition(spot, out var hit, 8f, NavMesh.AllAreas) ? hit.position + .2f * Vector3.up : spot;
                Physics.SyncTransforms();
                for (int frame = 0; frame < 10; frame++) yield return new WaitForFixedUpdate();
                // A teleport can skip the physics enter event; call it as the player's collider would.
                var playerCollider = caster.GetComponent<Collider>();
                if (playerCollider != null)
                    foreach (var script in scripts.Where(script => script != null))
                        AccessTools.Method(script.GetType(), "OnTriggerEnter")?.Invoke(script, new object[] { playerCollider });
                log($"Event: entered {label}");
                yield return new WaitForSecondsRealtime(2f);
            }
            }
            var spawnNow = AccessTools.Method(typeof(SpawnPoint), "SpawnNPC");
            int woken = 0;
            foreach (var spawn in SpawnPointManager.SpawnPointsInScene.Where(found => found != null && found.gameObject.scene.name == scene
                && found.isActiveAndEnabled && found.canSpawn && (found.SpawnedNPC == null || !found.MyNPCAlive)).ToList())
            {
                try { spawnNow.Invoke(spawn, new object[] { false }); woken++; }
                catch (Exception exception) { log($"Event: {spawn.name} could not spawn: {exception.InnerException?.Message ?? exception.Message}"); }
            }
            log($"Event: woke {woken} spawn points");
            yield return new WaitForSecondsRealtime(3f);
        }

        private static IEnumerable<object> CheckGlow(string scene, Character caster, string home, Action<string> log, Action<bool, string> check)
        {
            var inventory = GameData.PlayerStats.MyInv;
            var mainHand = inventory.EquipmentSlots.First(slot => AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType")(slot) == Item.SlotType.Primary);
            var weapon = DungeonLoot.EmpoweredSample(scene, 10, out var stat, out int bonus);
            check(weapon != null, "built an Exalted weapon");
            if (weapon == null) yield break;
            int before = DungeonLoot.AttunedBonus(stat);
            mainHand.MyItem = weapon;
            mainHand.Quantity = 1; // not the fusion rank of the last weapon held here
            mainHand.UpdateSlotImage();
            var parts = UnityEngine.Object.FindObjectsOfType<ModularParts>().FirstOrDefault(found => !found.isSimPlayer);
            parts?.UpdatePlayerVisuals(inventory.EquipmentSlots);
            yield return new WaitForSecondsRealtime(1.5f);
            int after = DungeonLoot.AttunedBonus(stat);
            // The same weapon can also carry an affix for this stat: that part is not the attunement.
            int affix = DungeonLoot.SampleAffix(weapon, stat);
            log($"Equipped {weapon.ItemName}: {stat} bonus {before} -> {after} (expected +{bonus}, and +{affix} from its affixes)");
            check(after - before == bonus + affix, "equipped weapon adds its attunement bonus");
            var glow = parts == null ? null : parts.WeaponR.GetComponentsInChildren<Transform>(true).FirstOrDefault(found => found.name == "AscendantRealms Weapon Glow");
            check(glow != null, "glow attached to the main-hand weapon");
            var light = glow == null ? null : glow.GetComponent<Light>();
            check(light != null && light.enabled && light.intensity > 0f, "glow light is on");
            if (light != null) log($"Glow colour #{ColorUtility.ToHtmlStringRGB(light.color)}, range {light.range:0.0}, intensity {light.intensity:0.00}");
            var camera = Camera.main;
            if (camera != null && glow != null)
            {
                // Frame the weapon for the screenshot.
                camera.transform.position = glow.position + caster.transform.forward * 1.6f + Vector3.up * .4f;
                camera.transform.LookAt(glow.position);
            }
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-live-glow.png"));
            yield return new WaitForSecondsRealtime(1f);
            mainHand.MyItem = GameData.PlayerInv.Empty;
            mainHand.UpdateSlotImage();
            parts?.UpdatePlayerVisuals(inventory.EquipmentSlots);
            yield return new WaitForSecondsRealtime(1f);
            check(parts == null || parts.WeaponR.GetComponentsInChildren<Transform>(true).All(found => found.name != "AscendantRealms Weapon Glow"),
                "glow goes when the weapon is unequipped");
        }
    }

    internal static partial class DungeonLoot
    {
        internal static bool InLootGroup(LootTable loot) => Find(loot).Family >= 0;

        // Checks a real corpse against the dungeon's rules. Returns how many tiered and attuned pieces it held.
        internal static (int Tiered, int Attuned) LiveCheck(LootTable loot, Item[] corpse, int tier, bool boss, Action<bool, string> check)
        {
            var (table, family) = Find(loot);
            string who = loot.GetComponent<NPC>()?.NPCName;
            check(table != null && family >= 0, who + " belongs to a loot group");
            if (table == null || family < 0) return (0, 0);
            check(table.Families[family].Boss == boss, who + " boss status matches its loot group");
            check(!corpse.Any(item => Gear(item) && !GeneratedId(item.Id)), who + " corpse holds no vanilla gear");
            // A boss may also carry its trophy.
            var tiered = corpse.Where(item => GeneratedId(item.Id) && !IsTrophyId(item.Id)).ToArray();
            int attuned = 0;
            foreach (var item in tiered)
            {
                bool decoded = Decode(EquipmentEnchantments.OriginalId(item), out var t2, out int f2, out int tier2, out int entry, out _);
                check(decoded && t2 == table && tier2 == tier, $"{who}: {item.ItemName} is this dungeon's Tier {tier} loot");
                if (!decoded) continue;
                if (boss)
                {
                    // Signature pieces are one item for the whole dungeon, whichever boss drops them.
                    check(f2 == (IsSignature(entry) ? SignatureFamily(table) : family) && item.RareItem, $"{who}: {item.ItemName} is this boss's gear");
                    if (IsAttuned(entry))
                    {
                        attuned++;
                        check(AttunedEntries(table, family, tier).Contains(entry), $"{who}: {item.ItemName} is one of its three attuned pieces");
                        check((GlowOf(item) != null) == (EmpowerGrade(entry, tier) > 0), $"{who}: {item.ItemName} glows only if Empowered");
                    }
                }
                else check(!table.Families[f2].Boss && !item.RareItem && !IsAttuned(entry), $"{who}: {item.ItemName} is trash loot, not boss gear");
            }
            check(attuned <= 1, who + " dropped at most one attuned piece");
            if (!boss) check(tiered.Length <= 1, who + " dropped at most one tiered piece");
            return (tiered.Length, attuned);
        }

        // An Empowered weapon from this dungeon's first boss at a tier, with its main attunement stat and bonus.
        internal static int SampleAffix(Item item, AtlasStat stat) => Mathf.RoundToInt(ItemAffixes(item)
            .Where(found => found.Affix.Hook == AffixHook.Atlas && found.Affix.Atlas == stat).Sum(found => found.Amount));

        internal static Item EmpoweredSample(string scene, int tier, out AtlasStat stat, out int bonus)
        {
            stat = AtlasStat.Health;
            bonus = 0;
            var table = Array.Find(Tables, candidate => candidate.Scene == scene);
            if (table == null) return null;
            int family = Array.FindIndex(table.Families, candidate => candidate.Boss);
            int entry = AttunedEntries(table, family, tier)[0];
            stat = AttunementOf(entry).Primary;
            bonus = PrimaryAmount(entry, tier);
            return Drop(table, family, tier, entry);
        }
    }
}
