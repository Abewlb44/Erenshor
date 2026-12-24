using System;
using System.Collections.Generic;
using System.Linq;

namespace AscendantRealms
{
    // classgear=1 in the live test: the equipment only one class can wear.
    internal static class ClassGearTest
    {
        internal static IEnumerable<object> Steps(Action<string> log, Action<bool, string> Check)
        {
            var natives = GameData.ItemDB.ItemDB.Where(item => item != null && !DungeonLoot.IsDungeonGear(item) && !(item.Id ?? "").StartsWith("ar_", StringComparison.Ordinal)
                && item.RequiredSlot != Item.SlotType.General && !string.IsNullOrEmpty(item.ItemName)).GroupBy(item => item.Id).Select(group => group.First()).ToArray();
            string Names(IEnumerable<Item> items) => string.Join(", ", items.GroupBy(item => item.RequiredSlot).OrderBy(group => group.Key).Select(group => $"{group.Key} {group.Count()}"));
            Item[] Only(IEnumerable<Item> items, string name) => items.Where(item => item.Classes != null && item.Classes.Where(one => one != null).Select(one => one.DisplayName).Distinct().SequenceEqual(new[] { name })).ToArray();
            var scenes = DungeonLoot.LootScenes.ToArray();
            var tiered = Enumerable.Range(1, 10).ToDictionary(tier => tier, tier => DungeonLoot.SamplePieces(tier)
                .Concat(scenes.SelectMany(scene => Enumerable.Range(0, DungeonLoot.SignatureClasses.Length).SelectMany(index => Enumerable.Range(0, DungeonLoot.SignatureKinds).Select(turn => DungeonLoot.SignaturePiece(scene, tier, index, turn)))))
                .Where(item => item != null).GroupBy(item => item.Id).Select(group => group.First()).ToArray());
            var levelling = scenes.SelectMany(DungeonLoot.AllLevelPieces).Where(item => item != null).GroupBy(item => item.Id).Select(group => group.First()).ToArray();
            log($"{scenes.Length} dungeons, {natives.Length} vanilla pieces, {tiered[1].Length} at Tier 1, {tiered[10].Length} at Tier 10, {levelling.Length} levelling pieces");
            foreach (string name in DungeonLoot.SignatureClasses)
            {
                var own = Only(natives, name);
                var wearable = natives.Count(item => item.Classes != null && item.Classes.Any(one => one != null && one.DisplayName == name));
                log($"{name}: vanilla {own.Length} of its own of {wearable} wearable [{Names(own)}]");
                log("    levels " + string.Join(" ", own.GroupBy(item => (item.ItemLevel - 1) / 10).OrderBy(group => group.Key).Select(group => $"{group.Key * 10 + 1}-{group.Key * 10 + 10}: {group.Count()}")) + " · e.g. " + string.Join(", ", own.OrderByDescending(item => item.ItemLevel).Take(6).Select(item => item.ItemName)));
                var shared = natives.Where(item => item.Classes != null && item.Classes.Where(one => one != null).Select(one => one.DisplayName).Distinct().Count() == 2 && item.Classes.Any(one => one != null && one.DisplayName == name))
                    .GroupBy(item => string.Join("+", item.Classes.Where(one => one != null).Select(one => one.DisplayName).Distinct().OrderBy(one => one)));
                foreach (var pair in shared) log($"    with one other: {pair.Key} {pair.Count()} [{Names(pair)}], e.g. {string.Join(", ", pair.OrderByDescending(item => item.ItemLevel).Take(9).Select(item => item.ItemName))}");
                foreach (var pair in tiered)
                {
                    var mine = Only(pair.Value, name);
                    log($"    Tier {pair.Key}: {mine.Length} [{Names(mine)}]");
                }
                var low = Only(levelling, name);
                log($"    levelling: {low.Length} [{Names(low)}]");
                Check(tiered.Values.All(items => Only(items, name).Length > 0) && low.Length > 0, $"{name} has tiered and levelling gear of its own in every tier");
            }
            // Any tier can dress every class: a weapon, armor and jewelry in each dungeon, every slot across them.
            {
                int dungeons = 0, wrong = 0, sets = 0;
                var kindsSeen = new HashSet<string>();
                string firstWrong = "";
                foreach (string where in DungeonLoot.LootScenes)
                {
                    dungeons++;
                    for (int tr = 1; tr <= 10; tr++)
                        for (int cls = 0; cls < DungeonLoot.SignatureClasses.Length; cls++)
                        {
                            sets++;
                            var trio = Enumerable.Range(0, DungeonLoot.SignatureKinds).Select(turn => DungeonLoot.SignaturePiece(where, tr, cls, turn)).ToArray();
                            bool good = trio.All(piece => piece != null && piece.Classes.Count == 1 && piece.Classes[0].DisplayName == DungeonLoot.SignatureClasses[cls]
                                    && piece.Lore.Contains(DungeonLoot.SignatureClasses[cls] + " signature") && ReferenceEquals(GameData.ItemDB.GetItemByID(piece.Id), piece))
                                && trio.Select(piece => piece.ItemName).Distinct().Count() == 3
                                && trio.Count(piece => piece.RequiredSlot is Item.SlotType.Primary or Item.SlotType.Secondary or Item.SlotType.PrimaryOrSecondary) == 1;
                            if (!good && wrong++ == 0) firstWrong = $" {where} T{tr} {DungeonLoot.SignatureClasses[cls]}: {string.Join(", ", trio.Select(piece => piece?.ItemName ?? "none"))}";
                            foreach (var piece in trio.Where(piece => piece != null)) kindsSeen.Add($"{tr}|{cls}|{piece.RequiredSlot}");
                            if (tr == 5 && where == "Krakengard") log($"  T5 {DungeonLoot.SignatureClasses[cls]}: " + string.Join(", ", trio.Select(piece => piece?.ItemName)));
                        }
                    yield return null;
                }
                var slotsWanted = new[] { Item.SlotType.Head, Item.SlotType.Neck, Item.SlotType.Chest, Item.SlotType.Back, Item.SlotType.Arm, Item.SlotType.Bracer, Item.SlotType.Hand, Item.SlotType.Waist, Item.SlotType.Leg, Item.SlotType.Foot, Item.SlotType.Ring };
                var missing = Enumerable.Range(1, 10).SelectMany(tr => Enumerable.Range(0, DungeonLoot.SignatureClasses.Length).SelectMany(cls => slotsWanted.Where(slot => !kindsSeen.Contains($"{tr}|{cls}|{slot}")).Select(slot => $"T{tr} {DungeonLoot.SignatureClasses[cls]} {slot}"))).ToArray();
                Check(wrong == 0, $"{dungeons} dungeons, {sets} sets of weapon, armor and jewelry, {wrong} wrong{firstWrong}");
                Check(missing.Length == 0, $"every class has a signature for every slot at every tier ({missing.Length} missing{(missing.Length > 0 ? ": " + string.Join(", ", missing.Take(6)) : "")})");
                Check(DungeonLoot.SignatureRollsForTest(5, GameData.PlayerStats, 6000, out string rolls), rolls);
            }
            yield return null;
        }
    }
}
