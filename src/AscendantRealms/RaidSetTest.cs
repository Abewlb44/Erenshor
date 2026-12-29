using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Set = AscendantRealms.RaidSets.Set;

namespace AscendantRealms
{
    // raidsets=1 in the live test, on a Heroic Tier: raid set bonuses, relics, marks and the exchange, on real enemies and items.
    internal static class RaidSetTest
    {
        private static bool allowed;
        private static bool OnlyMeasured(Character __instance, ref int __result)
        {
            if (allowed || __instance != GameData.PlayerStats?.Myself) return true;
            __result = 0;
            return false;
        }

        private static int[][] None() => new[] { new int[0], new int[0], new int[0], new int[0] };
        private static void Done()
        {
            RaidSets.PiecesForTest = null; RaidSets.RelicForTest = null; RaidSets.MarksForTest = null; RaidSets.TrickForTest = null; RaidSets.EchoAlwaysForTest = false; RaidSets.Struck = null; BossBoons.Struck = null;
            RaidSets.ResetForTest();
            BossBoons.ExactForTest = false;
            GameData.InCombat = false;
        }

        // A picture of the character, seen from the front.
        private static void Portrait(Transform who, string path)
        {
            var rig = new GameObject("Portrait");
            var camera = rig.AddComponent<Camera>();
            if (Camera.main != null) camera.CopyFrom(Camera.main);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.13f, .14f, .18f);
            camera.fieldOfView = 34f; camera.nearClipPlane = .05f; camera.farClipPlane = 4.6f;
            var centre = who.position + Vector3.up * 1.05f;
            rig.transform.position = centre + (who.forward * .92f + who.right * .38f).normalized * 3.9f + Vector3.up * .25f;
            rig.transform.LookAt(centre);
            var lamp = rig.AddComponent<Light>(); lamp.type = LightType.Point; lamp.range = 9f; lamp.intensity = 1.6f; lamp.color = Color.white;
            var surface = new RenderTexture(420, 640, 24); var pixels = new Texture2D(420, 640, TextureFormat.RGB24, false); var previous = RenderTexture.active;
            camera.targetTexture = surface; camera.Render(); RenderTexture.active = surface;
            pixels.ReadPixels(new Rect(0, 0, 420, 640), 0, 0); pixels.Apply(false);
            File.WriteAllBytes(path, pixels.EncodeToPNG());
            RenderTexture.active = previous; camera.targetTexture = null; surface.Release();
            UnityEngine.Object.Destroy(surface); UnityEngine.Object.Destroy(pixels); UnityEngine.Object.DestroyImmediate(rig);
        }

        private static IEnumerable<object> Items(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            var bags = player.MyInv;
            foreach (var set in RaidSets.All)
            {
                var pieces = DungeonLoot.SetSlots.Select(slot => RaidVault.Offer(set.Scene, slot, 10, player, 0)).ToArray();
                Check(pieces.Count(piece => piece != null && DungeonLoot.SetPiece(piece, out var info, out int at) && info == set && at == 10 && piece.Classes.Contains(player.CharacterClass)) >= 7,
                    $"{set.Name}: {pieces.Count(piece => piece != null)} of {pieces.Length} slots have a piece for this class: {string.Join(", ", pieces.Where(piece => piece != null).Select(piece => piece.ItemName))}");
                foreach (int at in new[] { 1, 5, 10 })
                {
                    var relic = DungeonLoot.RaidRelic(set.Scene, at);
                    bool again = relic != null && GameData.ItemDB.GetItemByID(relic.Id) == relic;
                    var boss = Enumerable.Range(0, 30).Select(seed => DungeonLoot.ContractPiece(set.Scene, relic.RequiredSlot, at, player.CharacterClass, seed, DungeonLoot.PieceKind.Boss)).Where(piece => piece != null).ToArray();
                    float Worth(Item item) => item.HP + 10f * item.AC + 5f * (item.Str + item.End + item.Dex + item.Agi + item.Int + item.Wis + item.Cha);
                    float usual = boss.Length == 0 ? 0f : boss.Average(Worth);
                    Check(again && relic.ItemIcon != null && relic.ItemName == set.Relic && DungeonLoot.ItemTier(relic) == at && relic.Classes.Contains(player.CharacterClass) && Worth(relic) > usual,
                        $"{relic?.ItemName} Tier {at}: {relic?.RequiredSlot}, worth {Worth(relic):0} against {usual:0} for a boss piece, HP {relic.HP} AC {relic.AC}, resists {relic.MR}/{relic.ER}/{relic.PR}/{relic.VR}");
                }
            }

            // --- Worn for real ---------------------------------------------------------------------------------------------------------
            var worn = bags.EquipmentSlots.Where(slot => slot != null).Select(slot => (slot, slot.MyItem, slot.Quantity)).ToArray();
            void Update() { EquipmentEnchantments.Invalidate(); bags.UpdatePlayerInventory(); player.CalcStats(); EquipmentEnchantments.Invalidate(); }
            var empty = GameData.PlayerInv.Empty;
            foreach (var one in worn) { one.slot.MyItem = empty; one.slot.Quantity = 1; }
            Update();
            yield return null;
            var forest = RaidSets.Of(Set.Forest);
            var places = DungeonLoot.SetSlots.Select(type => (Slot: bags.EquipmentSlots.FirstOrDefault(slot => slot != null && !slot.CosmeticOnly && slot.ThisSlotType == type), Piece: RaidVault.Offer(forest.Scene, type, type == Item.SlotType.Chest ? 4 : 10, player, 0)))
                .Where(pair => pair.Slot != null && pair.Piece != null).ToArray();
            var steps = new List<string>();
            foreach (var (slot, piece) in places.OrderBy(pair => pair.Piece.RequiredSlot == Item.SlotType.Chest ? 1 : 0).Take(6))
            {
                slot.MyItem = piece; slot.Quantity = 1;
                Update();
                yield return null;
                steps.Add($"{RaidSets.Pieces(Set.Forest)}:{RaidSets.TierOf(Set.Forest, 2)}/{RaidSets.TierOf(Set.Forest, 4)}/{RaidSets.TierOf(Set.Forest, 6)}");
                yield return null;
            }
            Check(places.Length >= 7 && steps.Last().StartsWith("6:10/10/") && steps[0] == "1:0/0/0", $"worn pieces are counted, each bonus at its weakest piece's tier: {string.Join(" ", steps)}");
            var totals = new float[Enum.GetValues(typeof(AtlasStat)).Length]; var enchants = new float[Enum.GetValues(typeof(EquipmentEnchantments.Kind)).Length + 8];
            RaidSets.AddTotals(totals, enchants);
            Check(totals[(int)AtlasStat.Healing] == 12f && totals[(int)AtlasStat.CompanionDamage] == 12f && totals[(int)AtlasStat.PeriodicDamage] == 12f, "two pieces of the First Forest: +12% healing, pet damage and damage over time");
            var panel = GameData.ItemInfoWindow;
            string words = RaidSets.Describe(places[0].Piece);
            Check(words.Contains("6 of 6 worn") && words.Contains("4 pieces: ") && words.Contains("For your class"), "a set piece tells what it gives");

            // --- Pictures of the real tooltips ---------------------------------------------------------------------------------------------
            RaidVault.SetForTest(forest.Scene, 10, 14, 6);
            RaidVault.SetForTest(RaidSets.Of(Set.Legion).Scene, 10, 20, 15);
            var cards = RaidSets.All.Select(set => (Name: set.Set + "-set", Item: RaidVault.Offer(set.Scene, Item.SlotType.Chest, 10, player, 0))).Concat(RaidSets.All.Select(set => (Name: set.Set + "-relic", Item: DungeonLoot.RaidRelic(set.Scene, 10))));
            foreach (var card in cards)
            {
                panel.DisplayItem(card.Item, new Vector2(Screen.width * .45f, Screen.height * .85f), 1, bags);
                yield return new WaitForSecondsRealtime(.4f);
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-raidset-{card.Name}.png"));
                yield return new WaitForSecondsRealtime(.4f);
                panel.CloseItemWindow();
            }

            // --- Boss marks on real pieces ---------------------------------------------------------------------------------------------------
            Check(RaidSets.Bosses.Length == Enum.GetValues(typeof(RaidSets.Mark)).Length && RaidSets.Bosses.Select((one, i) => (int)one.Mark == i).All(right => right)
                && RaidSets.All.All(set => DungeonClear.RaidBossNames(set.Scene).All(name => RaidSets.MarkOf(set.Scene, name) >= 0)) && RaidSets.Bosses.Select(one => one.Name).Distinct().Count() == RaidSets.Bosses.Length, $"{RaidSets.Bosses.Length} boss sets, one for every raid boss");
            int sound = 0, all0 = 0; string bad = "";
            for (int mark = 0; mark < RaidSets.Bosses.Length; mark++)
                foreach (int at in new[] { 1, 6, 10 })
                {
                    var piece = RaidVault.Offer(RaidSets.Bosses[mark].Scene, Item.SlotType.Chest, at, player, mark); var made = DungeonLoot.Marked(piece, mark);
                    all0++;
                    string grown = EquipmentEnchantments.AffixId(made.Id, EquipmentEnchantments.Options(made).FirstOrDefault(), 3, EquipmentEnchantments.Primary.Strength, "");
                    var enchanted = EquipmentEnchantments.Eligible(made) ? GameData.ItemDB.GetItemByID(grown) : made;
                    if (made != piece && DungeonLoot.BossMark(made) == mark && DungeonLoot.BossMark(enchanted) == mark && DungeonLoot.ItemTier(made) == at && DungeonLoot.ItemAffixes(made).Count == DungeonLoot.ItemAffixes(piece).Count
                        && GameData.ItemDB.GetItemByID(made.Id) == made && DungeonLoot.SceneOf(made) == RaidSets.Bosses[mark].Scene && DungeonLoot.SetPiece(made, out _, out _) && DungeonLoot.BossMark(piece) < 0 && DungeonLoot.Marked(made, mark) == made && DungeonLoot.Rarity(made) == DungeonLoot.Rarity(piece)) sound++;
                    else if (bad.Length < 300) bad += $" {made.Id}: {made != piece} {DungeonLoot.BossMark(made)} {(enchanted == null ? "no enchanted one" : DungeonLoot.BossMark(enchanted).ToString())} {DungeonLoot.ItemTier(made)} {DungeonLoot.SceneOf(made)} {made.HP}/{piece.HP} {DungeonLoot.ItemAffixes(made).Count}/{DungeonLoot.ItemAffixes(piece).Count} {GameData.ItemDB.GetItemByID(made.Id) == made};";
                }
            Check(sound == all0, $"{sound} of {all0} marked pieces are known by their mark, also when enchanted{bad}");
            // --- As strong as each other, and good at other things -----------------------------------------------------------------------
            int[] Attributes(Item item) => new[] { item.Str, item.End, item.Dex, item.Agi, item.Int, item.Wis, item.Cha };
            float Own(Item item, EquipmentEnchantments.Kind kind) => DungeonLoot.ItemAffixes(item).Where(one => one.Affix.Hook == DungeonLoot.AffixHook.Native && one.Affix.Enchant == kind).Sum(one => Mathf.RoundToInt(one.Amount));
            // Without what its affixes add.
            int[] Resists(Item item) => new[] { item.MR - (int)Own(item, EquipmentEnchantments.Kind.Spellward), item.ER - (int)Own(item, EquipmentEnchantments.Kind.Elementward), item.PR - (int)Own(item, EquipmentEnchantments.Kind.Antivenom), item.VR - (int)Own(item, EquipmentEnchantments.Kind.Voidward) };
            float Body(Item item) => item.HP - Own(item, EquipmentEnchantments.Kind.Vitality) + .3f * (item.Mana - Own(item, EquipmentEnchantments.Kind.Reservoir)) + 10f * (item.AC - Own(item, EquipmentEnchantments.Kind.Plated));
            string Mix(Item item) => string.Join(",", DungeonLoot.ItemAffixes(item).Select(one => DungeonLoot.AffixText(one.Affix, one.Amount)).OrderBy(text => text));
            int same0 = 0, twins = 0, bonuses = 0; var unequal = new List<string>();
            var tops = new HashSet<int>(); var bests = new HashSet<int>();
            foreach (var kind in DungeonLoot.SetSlots)
                foreach (int at in new[] { 1, 5, 10 })
                {
                    var plain = RaidSets.All.Select(set => RaidVault.Offer(set.Scene, kind, at, player, 3)).Where(one => one != null).ToArray();
                    var group = plain.Concat(Enumerable.Range(0, RaidSets.Bosses.Length).Select(mark => RaidVault.Offer(RaidSets.Bosses[mark].Scene, kind, at, player, 3, mark)).Where(one => one != null)).ToArray();
                    if (group.Length == 0) continue;
                    var first0 = group[0];
                    foreach (var one in group)
                    {
                        // A little of each piece came from its slot's own measure, which is the same for all of these.
                        if (Math.Abs(Attributes(one).Sum() - Attributes(first0).Sum()) <= 1 && Math.Abs(Resists(one).Sum() - Resists(first0).Sum()) <= 1 && Mathf.Abs(Body(one) / Body(first0) - 1f) < .02f) same0++;
                        else if (unequal.Count < 6) unequal.Add($"{one.ItemName} {Attributes(one).Sum()}/{Attributes(first0).Sum()} {Resists(one).Sum()}/{Resists(first0).Sum()} {Body(one):0}/{Body(first0):0}");
                        if (at < 10) continue;
                        tops.Add(Array.IndexOf(Attributes(one), Attributes(one).Max())); bests.Add(Array.IndexOf(Resists(one), Resists(one).Max()));
                    }
                    if (at == 10) twins += group.Length - group.Select(one => string.Join(",", Attributes(one).Concat(Resists(one)))).Distinct().Count() + group.Length - group.Select(Mix).Distinct().Count();
                    if (at == 10)
                        foreach (var pair in group.GroupBy(one => string.Join(",", Attributes(one).Concat(Resists(one)))).Concat(group.GroupBy(Mix)).Where(pair => pair.Count() > 1)) log($"  alike: {string.Join(" and ", pair.Select(one => one.ItemName + " " + one.Id))}: {pair.Key}");
                    foreach (var one in group.Where(one => one.Lore.Contains("critical damage") || one.Lore.Contains("on-hit proc chance"))) if (one.RequiredSlot == Item.SlotType.Bracer && one.Lore.Contains("\nWorn · +") && !DungeonGearBonuses.Has(one)) bonuses++;
                    if (kind == Item.SlotType.Chest && at == 10)
                        foreach (var one in group) log($"  {one.ItemName}: {string.Join("/", Attributes(one))} HP {one.HP} mana {one.Mana} AC {one.AC} resists {string.Join("/", Resists(one))}; {Mix(one)}; {(one.WornEffect ? one.WornEffect.SpellName : "no worn effect")}, {(one.ItemEffectOnClick ? one.ItemEffectOnClick.SpellName : "no use")}");
                }
            Check(unequal.Count == 0 && same0 > 200, $"{same0} raid pieces are as strong as the others of their slot and tier: {string.Join("; ", unequal)}");
            Check(twins == 0, $"no two pieces of a slot have the same stats or affixes ({twins} do)");
            Check(tops.Count >= 6 && bests.Count == 4, $"{tops.Count} of 7 attributes and {bests.Count} of 4 resistances are the best of some piece");
            // What the pieces do when used, over every design.
            foreach (var set in RaidSets.All)
            {
                var uses = DungeonLoot.SetSlots.SelectMany(kind => Enumerable.Range(0, 24).Select(design => RaidVault.Offer(set.Scene, kind, 10, player, design))).Where(one => one != null).GroupBy(one => one.Id).Select(one => one.First()).ToArray();
                log($"  {set.Name}: {uses.Length} pieces; used: {string.Join(", ", uses.GroupBy(one => one.ItemEffectOnClick ? one.ItemEffectOnClick.SpellName : "nothing").Select(one => $"{one.Key} {one.Count()}"))}; worn: {string.Join(", ", uses.GroupBy(one => one.WornEffect ? one.WornEffect.SpellName : "nothing").Select(one => $"{one.Key} {one.Count()}"))}");
            }
            Check(bonuses == 0, "built-in bonuses work on marked pieces too");
            foreach (var set in RaidSets.All)
            {
                var designs = Enumerable.Range(0, 12).Select(design => RaidVault.Offer(set.Scene, Item.SlotType.Chest, 10, player, design)).Where(one => one != null).GroupBy(one => one.Id).Select(one => one.First()).ToArray();
                Check(designs.Length >= 2 && designs.Select(one => string.Join(",", Attributes(one))).Distinct().Count() == designs.Length, $"{set.Name}: {designs.Length} different chests for this class: {string.Join("; ", designs.Select(one => one.ItemName + " " + string.Join("/", Attributes(one))))}");
            }
            var frost = Array.FindIndex(RaidSets.Bosses, one => one.Mark == RaidSets.Mark.Frost);
            var three = bags.EquipmentSlots.Where(slot => slot != null && !slot.CosmeticOnly && (slot.ThisSlotType == Item.SlotType.Head || slot.ThisSlotType == Item.SlotType.Leg || slot.ThisSlotType == Item.SlotType.Foot)).ToArray();
            foreach (var slot in three) slot.MyItem = RaidVault.Offer("PlaneOfBrax", slot.ThisSlotType, 7, player, 0, frost);
            Update(); yield return null; Update(); yield return null;
            Check(RaidSets.MarkCount(RaidSets.Mark.Frost) == 3 && RaidSets.MarkTier(RaidSets.Mark.Frost, 3) == 7 && RaidSets.Pieces(Set.Winds) == 3, "three marked pieces worn count for Frost and for the Four Winds");
            int named = 0; string wrong = "";
            var pictures = new HashSet<int>();
            for (int mark = 0; mark < RaidSets.Bosses.Length; mark++)
                foreach (var kind in DungeonLoot.SetSlots)
                    foreach (int at in new[] { 1, 5, 10 })
                    {
                        var piece = RaidVault.Offer(RaidSets.Bosses[mark].Scene, kind, at, player, mark); var made = DungeonLoot.Marked(piece, mark);
                        if (piece == null) continue;
                        var look = RaidSets.BossLooks[mark];
                        if (made.ItemName.StartsWith(look.Owner + " ") && !made.ItemName.Any(char.IsDigit) && !made.ItemName.Contains("  ") && made.ItemName.Contains(RaidSets.VersionName(RaidSets.Of(RaidSets.Bosses[mark].Scene).Set, at)) && made.ItemIcon != piece.ItemIcon && made.ItemIcon != null
                            && made.ItemPrimaryColor == look.Dark && piece.ItemPrimaryColor != look.Dark && DungeonLoot.WornAlikeForTest(piece, made)) named++;
                        else wrong += $" {made.ItemName};";
                    }
            Check(named > 400 && wrong == "", $"{named} marked pieces carry their boss's name and colours, and are worn in the cut of each class{wrong}");
            Check(RaidSets.BossLooks.Length == RaidSets.Bosses.Length && RaidSets.BossLooks.Select(one => one.Owner).Distinct().Count() == RaidSets.Bosses.Length && RaidSets.BossLooks.Select(one => one.Dark).Distinct().Count() == RaidSets.Bosses.Length, "every boss has a name and colours of its own");
            // How they look when worn: the plain set, then each of its bosses.
            var armor = bags.EquipmentSlots.Where(slot => slot != null && !slot.CosmeticOnly && Array.IndexOf(DungeonLoot.SetSlots, slot.ThisSlotType) >= 0).ToArray();
            var armorWas = armor.Select(slot => slot.MyItem).ToArray();
            foreach (var set in RaidSets.All)
                foreach (int mark in new[] { -1 }.Concat(Enumerable.Range(0, RaidSets.Bosses.Length).Where(i => RaidSets.Bosses[i].Scene == set.Scene)))
                {
                    foreach (var slot in armor) { slot.MyItem = RaidVault.Offer(set.Scene, slot.ThisSlotType, 10, player, 0, mark) ?? empty; slot.Quantity = 1; }
                    Update();
                    yield return new WaitForSecondsRealtime(.5f);
                    Portrait(player.transform, Path.Combine(home, $"ascendant-raidset-worn-{set.Set}-{mark + 1:00}.png"));
                }
            for (int i = 0; i < armor.Length; i++) armor[i].MyItem = armorWas[i];
            Update(); yield return null;
            foreach (int mark in Enumerable.Range(0, RaidSets.Bosses.Length))
            {
                var card = RaidVault.Offer(RaidSets.Bosses[mark].Scene, DungeonLoot.SetSlots[mark % DungeonLoot.SetSlots.Length], 10, player, mark, mark) ?? RaidVault.Offer(RaidSets.Bosses[mark].Scene, Item.SlotType.Chest, 10, player, mark, mark);
                panel.DisplayItem(card, new Vector2(Screen.width * .45f, Screen.height * .85f), 1, bags);
                yield return new WaitForSecondsRealtime(.4f);
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-raidset-mark{mark}.png"));
                yield return new WaitForSecondsRealtime(.4f);
                panel.CloseItemWindow();
            }

            // --- One relic ---------------------------------------------------------------------------------------------------------------
            var neck = bags.EquipmentSlots.First(slot => slot != null && slot.ThisSlotType == Item.SlotType.Neck);
            var ring1 = bags.EquipmentSlots.First(slot => slot != null && slot.ThisSlotType == Item.SlotType.Ring);
            var bag = bags.StoredSlots.First(slot => slot != null && (slot.MyItem == null || slot.MyItem == empty));
            var check = AccessTools.DeclaredMethod(typeof(ItemIcon), "DoInitialChecks", Type.EmptyTypes);
            var swap = AccessTools.Field(typeof(ItemIcon), "SwapWith");
            bool May(ItemIcon from, ItemIcon to) { var was = swap.GetValue(from); swap.SetValue(from, to); bool result = (bool)check.Invoke(from, null); swap.SetValue(from, was); return result; }
            var (held, heldCount) = (bag.MyItem, bag.Quantity);
            bag.MyItem = DungeonLoot.RaidRelic(RaidSets.Of(Set.Winds).Scene, 10); bag.Quantity = 1;
            bool first = May(bag, ring1);
            neck.MyItem = DungeonLoot.RaidRelic(forest.Scene, 10); neck.Quantity = 1;
            bool second = May(bag, ring1);
            bag.MyItem = DungeonLoot.RaidRelic(RaidSets.Of(Set.Legion).Scene, 10);
            bool instead = May(bag, neck);
            Check(first && !second && instead, $"one raid relic can be worn, not two, and it can be exchanged for another ({first}, {second}, {instead})");
            bag.MyItem = held; bag.Quantity = heldCount;

            // --- Marks -------------------------------------------------------------------------------------------------------------------
            foreach (var set in RaidSets.All)
            {
                string last = RaidVows.LastBoss(set.Scene);
                var names = DungeonClear.RaidBossNames(set.Scene).ToArray();
                int all = names.Sum(name => RaidVault.MarksFor(set.Scene, name, 0));
                Check(names.Contains(last) && all >= 5 && all <= 8 && RaidVault.MarksFor(set.Scene, last, 3) == RaidVault.MarksFor(set.Scene, last, 0) + 3, $"{set.Name}: {all} marks for all {names.Length} bosses, {RaidVault.MarksFor(set.Scene, last, 0)} of them from {last}");
            }
            string land = forest.Scene;
            RaidVault.SetForTest(land, 9, 0, 0);
            RaidVault.SetForTest(land, 10, 0, 0);
            RaidVault.BossFell(land, RaidVows.LastBoss(land), 10); RaidVault.BossFell(land, "A rat", 10); RaidVault.BossFell(land, RaidVows.LastBoss(land), 0);
            int got = RaidVault.Marks(land, 10);
            Check(got == RaidVault.MarksFor(land, RaidVows.LastBoss(land), 0) && RaidVault.Marks(land, 9) == 0, $"the last boss leaves {got} marks of its own tier, and none in normal mode");
            Check(!RaidVault.Buy(land, Item.SlotType.Head, 10, 0, out string message), "too few marks: " + message);
            RaidVault.SetForTest(land, 10, RaidVault.PiecePrice + RaidVault.RelicPrice, 0);
            int Owned(string id) => bags.StoredSlots.Count(slot => slot?.MyItem != null && slot.MyItem.Id == id);
            var bought = RaidVault.Offer(land, Item.SlotType.Head, 10, player, 0); var prize = RaidVault.Offer(land, null, 10, player, 0);
            int had = Owned(bought.Id), hadRelic = Owned(prize.Id);
            bool ok = RaidVault.Buy(land, Item.SlotType.Head, 10, 0, out message) & RaidVault.Buy(land, null, 10, 0, out string message2);
            Check(ok && Owned(bought.Id) == had + 1 && Owned(prize.Id) == hadRelic + 1 && RaidVault.Marks(land, 10) == 0, $"{message} {message2}");
            foreach (var slot in bags.StoredSlots.Where(slot => slot?.MyItem != null && (slot.MyItem.Id == bought.Id || slot.MyItem.Id == prize.Id))) { slot.MyItem = empty; slot.Quantity = 1; }
            var stages = new List<string>();
            foreach (int more in new[] { 0, 1, 1, 3, 4, 5, 3 }) { RaidVault.VowsKept(land, more); stages.Add($"{RaidVault.Kept(land)}:{RaidVault.Awakened(land)}"); }
            Check(string.Join(" ", stages) == "0:1 1:1 2:2 5:3 9:4 14:5 17:5" && RaidVault.StageOf(land, 1) == 1 && RaidVault.StageOf(land, 8) == 5 && RaidVault.StageOf(land, 5) == 3, "a relic awakens with vows kept, as far as its tier allows: " + string.Join(" ", stages));
            RaidVault.SetForTest(land, 7, 11, 17);
            RaidVault.Reload();
            Check(RaidVault.Marks(land, 7) == 11 && RaidVault.Kept(land) == 17, "marks and awakening are saved with the character");

            // The page on the board.
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            foreach (var set in RaidSets.All) RaidVault.SetForTest(set.Scene, tier, 13, 6);
            Check(Enumerable.Range(0, RaidSets.All.Length).All(raid => plugin.NormalMarksForTest(raid) == 0), "on Normal every raid shows a picture for each piece and its relic");
            plugin.ShowMarksForTest(0);
            yield return new WaitForSecondsRealtime(1.2f);
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-raidset-marks.png"));
            yield return new WaitForSecondsRealtime(.5f);
            plugin.ShowMarksForTest(2, frost);
            yield return new WaitForSecondsRealtime(1f);
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-raidset-marks2.png"));
            yield return new WaitForSecondsRealtime(.5f);
            AccessTools.Field(typeof(AscendantRealmsPlugin), "contractsOpen").SetValue(plugin, false);
            foreach (var one in worn) { one.slot.MyItem = one.MyItem; one.slot.Quantity = one.Quantity; }
            foreach (var set in RaidSets.All) RaidVault.SetForTest(set.Scene, tier, 0, 0);
            Update();
            yield return null;

            RaidSets.PiecesForTest = None(); RaidSets.ResetForTest();
        }

        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Harmony harmony, string part, Action<string> log, Action<bool, string> Check)
        {
            // raidsets=items or raidsets=fight does one half.
            // raidsets=measure compares the damage of a fight in full raid gear: without a set, with each, and with each relic.
            bool items = part != "fight" && part != "measure" && part != "legion" && part != "bosses", fight = part != "items";
            Champions.Paused = ZoneEvents.Paused = true;
            DungeonTwists.Force(DungeonTwists.Twist.None);
            foreach (string name in new[] { nameof(Character.DamageMe), nameof(Character.MagicDamageMe), nameof(Character.BleedDamageMe) })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), name), prefix: new HarmonyMethod(typeof(RaidSetTest), nameof(OnlyMeasured)) { priority = Priority.First + 1 });
            var caster = player.Myself;
            yield return new WaitForSecondsRealtime(3f);
            var active = SceneManager.GetActiveScene();
            bool reaver = FusionGameplay.IsReaver(player), paladin = FusionGameplay.IsPaladin(player);
            FusionGameplay.BoonLearnForTest();
            BossBoons.HoldForTest();
            BossBoons.ExactForTest = true;
            void Wearing(Set set, int count, int at = 10) { var all = None(); all[(int)set] = Enumerable.Repeat(at, count).ToArray(); RaidSets.PiecesForTest = all; RaidSets.RelicForTest = null; RaidSets.ResetForTest(); }
            void Bearing(Set set, int stage) { RaidSets.PiecesForTest = None(); RaidSets.RelicForTest = (set, stage); RaidSets.ResetForTest(); }

            if (DungeonClear.IsRaid(scene))
            {
                // What really happens when its bosses fall.
                string last = RaidVows.LastBoss(scene);
                RaidVault.SetForTest(scene, tier, 0, 0);
                BossBoons.BossFell(last);
                int once = RaidVault.Marks(scene, tier);
                BossBoons.BossFell(last);
                Check(once == RaidVault.MarksFor(scene, last, RaidVows.Count(RaidVows.Sworn)) && RaidVault.Marks(scene, tier) == once, $"{last} falls: {once} marks, only once");
                BossBoons.HoldForTest();
                var npc = Resources.FindObjectsOfTypeAll<NPC>().Where(one => one.gameObject.scene == active && DungeonClear.BossName(one) == last && one.GetComponent<LootTable>() != null).OrderByDescending(one => one.gameObject.activeInHierarchy).FirstOrDefault();
                if (npc == null) log($"  {last} is not in the scene yet");
                else
                {
                    var loot = npc.GetComponent<LootTable>(); var (drops, quality) = (loot.ActualDrops, loot.ActualDropsQual); int relics = 0; bool sound = true;
                    for (int i = 0; i < 2000; i++)
                    {
                        loot.ActualDrops = new List<Item>(); loot.ActualDropsQual = new List<int>();
                        RaidVault.AddReward(loot, npc.GetComponent<Character>());
                        relics += loot.ActualDrops.Count; sound &= loot.ActualDrops.Count == loot.ActualDropsQual.Count && loot.ActualDrops.All(item => DungeonLoot.IsRaidRelic(item, out var info, out int at) && info.Scene == scene && at == tier);
                    }
                    (loot.ActualDrops, loot.ActualDropsQual) = (drops, quality);
                    if (relics == 0 && !RaidVows.Fights(npc.GetComponent<Character>())) log($"  {last} does not fight yet, so it leaves nothing");
                    else Check(sound && relics > 420 && relics < 580, $"{last} leaves its relic {relics / 20f:0.#}% of the time");
                }
                RaidVault.SetForTest(scene, tier, 0, 0);
            }

            if (part == "stats")
            {
                // The game's own calculations for this character in each raid's armor, against the same armor without a focus.
                var worn = player.MyInv.EquipmentSlots.Where(slot => slot != null).Select(slot => (slot, slot.MyItem, slot.Quantity)).ToArray();
                var foe = Resources.FindObjectsOfTypeAll<NPC>().Where(one => one.gameObject.scene == active && one.GetComponent<Stats>() != null).Select(one => one.GetComponent<Stats>()).OrderByDescending(one => one.Level).First();
                float[] Put(string from, int design, int mark, bool even)
                {
                    DungeonLoot.SetEvenForTest(even);
                    foreach (var slot in player.MyInv.EquipmentSlots.Where(slot => slot != null && !slot.CosmeticOnly && Array.IndexOf(DungeonLoot.SetSlots, slot.ThisSlotType) >= 0))
                    {
                        var piece = RaidVault.Offer(from, slot.ThisSlotType, Math.Max(1, tier), player, design, mark);
                        if (piece != null) { slot.MyItem = piece; slot.Quantity = 1; }
                    }
                    EquipmentEnchantments.Invalidate(); player.MyInv.UpdatePlayerInventory(); player.CalcStats(); player.CalcStats();
                    return FusionGameplay.PowerForTest(player, foe);
                }
                var ratios = new List<float[]>();
                foreach (var set in RaidSets.All)
                    foreach (int mark in new[] { -1 }.Concat(Enumerable.Range(0, RaidSets.Bosses.Length).Where(one => RaidSets.Bosses[one].Scene == set.Scene)))
                    {
                        var even = Put(set.Scene, 3, mark, true); var now = Put(set.Scene, 3, mark, false);
                        ratios.Add(now.Select((value, i) => value / Math.Max(1f, even[i])).ToArray());
                        log($"  {set.Name}{(mark < 0 ? "" : ", " + RaidSets.Bosses[mark].Boss)}: " + string.Join(", ", new[] { "weapon", "weapon crit", "spell", "spell crit", "health", "mana", "armor" }.Select((name, i) => $"{name} {now[i]:0} ({now[i] / Math.Max(1f, even[i]) - 1f:+0%;-0%;0%})")) + $"; attributes {player.GetCurrentStr()}/{player.GetCurrentEnd()}/{player.GetCurrentDex()}/{player.GetCurrentAgi()}/{player.GetCurrentInt()}/{player.GetCurrentWis()}/{player.GetCurrentCha()}, resists {player.GetCurrentMR()}/{player.GetCurrentER()}/{player.GetCurrentPR()}/{player.GetCurrentVR()}");
                    }
                DungeonLoot.SetEvenForTest(false);
                foreach (var one in worn) { one.slot.MyItem = one.MyItem; one.slot.Quantity = one.Quantity; }
                EquipmentEnchantments.Invalidate(); player.MyInv.UpdatePlayerInventory(); player.CalcStats();
                foreach (var (i, name) in new[] { (0, "weapon damage"), (2, "spell damage") }) // At Tier 1 a little more Dexterity passes a step in the game's hit calculation that even pieces just miss.
                    Check(ratios.All(one => one[i] > .65f && one[i] < (tier < 2 ? 1.8f : 1.3f)), $"{name} is {ratios.Min(one => one[i]):0.00} to {ratios.Max(one => one[i]):0.00} of what even pieces give");
                Done(); yield break;
            }

            if (items) foreach (var step in Items(scene, tier, player, home, log, Check)) yield return step;
            if (!fight) { Done(); yield break; }

            // --- The enemies ------------------------------------------------------------------------------------------------------------
            var foes = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene == active && DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, scene)).Select(npc => npc.GetComponent<Character>())
                .Where(one => one != null && one.Alive && one.MyStats != null && !one.Invulnerable && one.Master == null && one.MyStats.CurrentHP > 0).OrderBy(one => Vector3.Distance(one.transform.position, caster.transform.position)).ToList();
            var center = foes[0].transform.position;
            const int Big = 40000000;
            var ring = new List<Character>();
            void Place(Character who, Vector3 at)
            {
                if (NavMesh.SamplePosition(at, out var ground, 3f, NavMesh.AllAreas)) at = ground.position;
                var agent = who.GetComponent<NavMeshAgent>();
                if (agent != null && agent.enabled && agent.isOnNavMesh) agent.Warp(at); else who.transform.position = at;
            }
            void Refill()
            {
                ring.RemoveAll(one => one == null || !one.Alive);
                foreach (var one in foes) if (ring.Count < 6 && one != null && one.Alive && !ring.Contains(one) && one.MyStats.CurrentHP > 0) ring.Add(one);
            }
            var resists = typeof(Stats).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                .Where(field => (field.FieldType == typeof(int) || field.FieldType == typeof(float)) && System.Text.RegularExpressions.Regex.IsMatch(field.Name, "^(Current|Base)(MR|ER|PR|VR)$")).ToArray();
            var resistOf = new Dictionary<string, int>();
            void Hold()
            {
                for (int i = 0; i < ring.Count; i++)
                {
                    var one = ring[i];
                    if (one == null || !one.Alive) continue;
                    one.MyNPC.enabled = false;
                    var agent = one.GetComponent<NavMeshAgent>();
                    if (agent != null && agent.enabled && agent.isOnNavMesh) agent.isStopped = true;
                    one.MyNPC.CurrentAggroTarget = caster;
                    if (one.MyStats.CurrentMaxHP < 1000000) one.MyStats.CurrentHP = one.MyStats.CurrentMaxHP = Big;
                    foreach (var field in resists) field.SetValue(one.MyStats, Convert.ChangeType(0, field.FieldType));
                    var at = center + (i == 0 ? Vector3.zero : Quaternion.Euler(0f, i * 60f, 0f) * Vector3.forward * 2.5f);
                    if (Vector3.Distance(one.transform.position, at) > 1.5f) Place(one, at);
                }
                GameData.PlayerControl.CurrentTarget = ring[0];
                GameData.InCombat = true;
                player.CurrentMana = player.GetCurrentMaxMana();
            }
            var struck = new List<(string Name, Character Foe, int Amount)>();
            RaidSets.Struck = (name, foe, amount) => struck.Add((name, foe, amount));
            var boons = new List<string>();
            BossBoons.Struck = (name, foe, amount) => boons.Add(name);
            Refill();
            if (NavMesh.SamplePosition(center + 3.5f * Vector3.back, out var beside, 4f, NavMesh.AllAreas)) caster.transform.position = beside.position + .2f * Vector3.up;
            Hold();
            Physics.SyncTransforms();
            GameData.PlayerCombat.ForceAttackOff();
            IEnumerable<object> Wait(float seconds) { float end = Time.time + seconds; while (Time.time < end) { Hold(); yield return null; } }
            void Fresh() { Refill(); Hold(); foreach (var one in ring) one.MyStats.CurrentHP = one.MyStats.CurrentMaxHP = Big; struck.Clear(); boons.Clear(); RaidSets.Twists = 0; }
            int Hit(Character foe, int amount = 100000, GameData.DamageType type = GameData.DamageType.Magic, bool critical = false, Character by = null)
            {
                foe.MyStats.SpellShield = 0;
                int before = foe.MyStats.CurrentHP, lost = 0;
                for (int i = 0; i < 20 && lost <= 0; i++)
                {
                    if (type == GameData.DamageType.Physical) foe.DamageMe(amount, true, type, by ?? caster, false, critical, amount); else foe.MagicDamageMe(amount, true, type, by ?? caster, 0f, amount);
                    lost = before - Math.Max(0, foe.MyStats.CurrentHP);
                }
                return lost;
            }
            int Taken(int amount, Character by, bool deadly = false)
            {
                int health = player.CurrentHP;
                if (!deadly) player.CurrentHP = 50000000;
                bool safe = caster.Invulnerable;
                caster.Invulnerable = false; allowed = true;
                int before = player.CurrentHP, lost = 0;
                for (int i = 0; i < 40 && lost == 0; i++) { caster.MagicDamageMe(amount, false, GameData.DamageType.Magic, by, 0f, amount); lost = before - player.CurrentHP; }
                allowed = false; caster.Invulnerable = safe;
                if (!deadly) player.CurrentHP = health;
                return lost;
            }
            List<(string Name, Character Foe, int Amount)> By(string name) => struck.Where(one => one.Name == name).ToList();
            bool Is(double value, double wanted, double slack = .06) => Math.Abs(value - wanted) <= wanted * slack + 2;
            string Say(string name) => $"{By(name).Count} strikes of {string.Join("/", By(name).Select(one => one.Amount).Distinct().Take(4))}";

            RaidSets.PiecesForTest = None(); RaidSets.ResetForTest();
            Fresh();
            foreach (var step in Wait(1f)) yield return step;
            RaidSets.MarksForTest = null;
            foreach (var one in ring.ToArray()) { Hit(one); Hit(one); if (Hit(one) == 100000) continue; log($"  {one.MyStats.MyName} is left out"); ring.Remove(one); foes.Remove(one); }
            Refill(); Hold();
            foreach (var step in Wait(.3f)) yield return step;
            int plain = Hit(ring[0]);
            log($"  max health {player.CurrentMaxHP}");
            Check(ring.Count >= 5 && plain == 100000 && struck.Count == 0, $"a steady hit to measure with ({plain}, {ring.Count} enemies), and nothing without a set");

            var keystones = FusionGameplay.BoonKeystones();
            string strike = null;
            if (part == "bosses")
            {
                void Bear(params (RaidSets.Mark, int, int)[] marks) { RaidSets.PiecesForTest = None(); RaidSets.RelicForTest = null; RaidSets.MarksForTest = marks; RaidSets.ResetForTest(); }
                IEnumerable<object> With(RaidSets.Mark mark, int count = 3) { Bear((mark, count, 10)); foreach (var step in Wait(.6f)) yield return step; Fresh(); player.CurrentHP = player.CurrentMaxHP; FusionGameplay.BoonClearWardForTest(); }
                void Poison(Character foe) => FusionGameplay.BoonTicksForTest(() => Hit(foe));
                string Marks(string name) => $"{RaidSets.Bosses.First(one => one.Name == name).Boss}: {Say(name)}";

                foreach (var step in With(RaidSets.Mark.Mother)) yield return step;
                Taken(500, ring[0]); foreach (var step in Wait(1f)) yield return step;
                player.CurrentHP = Mathf.RoundToInt(player.CurrentMaxHP * .45f); int low1 = player.CurrentHP;
                { bool safe = caster.Invulnerable; caster.Invulnerable = false; allowed = true; for (int i = 0; i < 30 && player.CurrentHP >= low1; i++) caster.MagicDamageMe(2, false, GameData.DamageType.Magic, ring[0], 0f, 2); allowed = false; caster.Invulnerable = safe; }
                low1 = player.CurrentHP; foreach (var step in Wait(5f)) yield return step;
                Check(player.CurrentHP - low1 >= player.CurrentMaxHP * .19f, $"Fernalla: from {low1} healed by {player.CurrentHP - low1} of {player.CurrentMaxHP}");
                Check(caster.Alive, "the character is still alive");
                if (!caster.Alive) { Done(); yield break; }

                foreach (var step in With(RaidSets.Mark.Bark)) yield return step;
                Hit(ring[0]); int wardSeen = 0;
                for (int i = 0; i < 8; i++) { Taken(500, ring[0]); foreach (var step in Wait(.28f)) { wardSeen = Math.Max(wardSeen, FusionGameplay.BoonWardForTest); yield return step; } }
                Check(By("Living Bark").Count >= 2 && Is(By("Living Bark")[0].Amount, 60000) && wardSeen > 0, $"{Marks("Living Bark")}, ward {wardSeen}");

                foreach (var step in With(RaidSets.Mark.Luck)) yield return step;
                RaidSets.TrickForTest = 0;
                for (int i = 0; i < 7; i++) Hit(ring[0]);
                foreach (var step in Wait(.3f)) yield return step;
                Check(By("Jinx's Luck").Count == 1 && Is(By("Jinx's Luck")[0].Amount, 100000), Marks("Jinx's Luck"));
                RaidSets.TrickForTest = null;

                foreach (var step in With(RaidSets.Mark.Rush)) yield return step;
                for (int i = 0; i < 25; i++) Hit(ring[0]);
                int rushed = Hit(ring[0]);
                Check(Is(rushed, 115000, .01), $"Sprinkles: after 25 hits, {rushed}");

                foreach (var step in With(RaidSets.Mark.Rot)) yield return step;
                Poison(ring[0]); foreach (var step in Wait(.3f)) yield return step;
                Check(By("Spreading Blight").Count(one => one.Foe != ring[0] && Is(one.Amount, 35000)) == 1, $"Xjeris: {Say("Spreading Blight")}");

                foreach (var step in With(RaidSets.Mark.Crescent)) yield return step;
                Hit(ring[0]); foreach (var step in Wait(.6f)) yield return step; Hit(ring[0]); foreach (var step in Wait(.6f)) yield return step;
                int stars = By("Falling Crescent").Count;
                Check(stars >= ring.Count && stars < 2 * ring.Count && By("Falling Crescent").Any(one => Is(one.Amount, 100000 * RaidSets.CrescentShare)), Marks("Falling Crescent"));

                foreach (var step in With(RaidSets.Mark.Counsel)) yield return step;
                int rich = Hit(ring[0]); player.CurrentMana = player.GetCurrentMaxMana() / 2; int poor = Hit(ring[0]);
                Check(Is(rich, 108000, .01) && Is(poor, 100000, .01), $"Khorso: {rich} with mana, {poor} with half of it");

                foreach (var step in With(RaidSets.Mark.Nadir)) yield return step;
                int over = Hit(ring[0]); ring[0].MyStats.CurrentHP = Big / 4; int under = Hit(ring[0]);
                foreach (var step in With(RaidSets.Mark.Zenith)) yield return step;
                int over2 = Hit(ring[0]); ring[0].MyStats.CurrentHP = Big / 4; int under2 = Hit(ring[0]);
                Bear((RaidSets.Mark.Nadir, 2, 10), (RaidSets.Mark.Zenith, 2, 10)); foreach (var step in Wait(.6f)) yield return step; Fresh();
                int both = Hit(ring[0]);
                Check(Is(over, 100000, .01) && Is(under, 110000, .01) && Is(over2, 110000, .01) && Is(under2, 100000, .01) && Is(both, 104000, .01), $"Nadir {over}/{under}, Zenith {over2}/{under2}, two of each {both}");

                foreach (var step in With(RaidSets.Mark.Faith)) yield return step;
                float Blow() { int damage = player.CurrentMaxHP, same = damage; RaidSets.Before(caster, ring[0], true, false, ref damage, ref same); return damage / (float)player.CurrentMaxHP; }
                float firm = Blow(), second1 = Blow();
                Check(Is(firm * 1000, 650, .01) && second1 == 1f, $"Animation of Faith: a great blow does {firm:0%}, the next {second1:0%}");

                foreach (var step in With(RaidSets.Mark.Grace)) yield return step;
                Hit(ring[0]); for (int i = 0; i < 4; i++) { player.HealMe(player.CurrentMaxHP / 20); foreach (var step in Wait(.55f)) yield return step; }
                Check(By("Radiant Grace").Count >= 2 && Is(By("Radiant Grace")[0].Amount, 60000), Marks("Radiant Grace"));

                foreach (var step in With(RaidSets.Mark.Fourfold)) yield return step;
                Hit(ring[0]); Hit(ring[0], type: GameData.DamageType.Physical); Hit(ring[0], type: GameData.DamageType.Poison); Hit(ring[0], type: GameData.DamageType.Physical); Hit(ring[0]);
                Check(Is(RaidSets.HitFactorForTest(ring[0]) * 1000, 1120, .005), $"Brax: {RaidSets.HitFactorForTest(ring[0]):0.00} times after five kinds in turn");

                foreach (var step in With(RaidSets.Mark.Echo)) yield return step;
                RaidSets.EchoAlwaysForTest = true; Hit(ring[0]); Hit(ring[0], type: GameData.DamageType.Physical); foreach (var step in Wait(.4f)) yield return step; RaidSets.EchoAlwaysForTest = false;
                Check(By("Mizuki's Echo").Count == 1 && Is(By("Mizuki's Echo")[0].Amount, 40000), Marks("Mizuki's Echo"));

                foreach (var step in With(RaidSets.Mark.Frost)) yield return step;
                for (int i = 0; i < 10; i++) Hit(ring[0]);
                float slowed = RaidSets.SlowOf(ring[0].MyStats);
                foreach (var step in Wait(.3f)) yield return step;
                Check(By("Heart of Frost").Count >= ring.Count && By("Heart of Frost").Any(one => Is(one.Amount, 100000 * RaidSets.FrostShare)) && slowed == RaidSets.FrostSlow, $"{Marks("Heart of Frost")}, slowed {slowed}");

                foreach (var step in With(RaidSets.Mark.Inferno)) yield return step;
                Hit(ring[0]); foreach (var step in Wait(.3f)) yield return step;
                int eruptions = By("Eruption").Count;
                var doomed = ring[ring.Count - 1]; doomed.MyStats.CurrentHP = 1; Hit(doomed); foreach (var step in Wait(.4f)) yield return step;
                Check(eruptions >= ring.Count && Is(By("Eruption")[0].Amount, 50000 * RaidSets.InfernoShare) && By("Heart of Inferno").Count >= 2, $"{Marks("Heart of Inferno")}, eruption {Say("Eruption")}");

                foreach (var step in With(RaidSets.Mark.Flame)) yield return step;
                Hit(ring[0]); Taken(500, ring[0]); foreach (var step in Wait(5f)) yield return step;
                Check(By("Warder's Flame").Count >= 4 && Is(By("Warder's Flame")[0].Amount, 100000 * RaidSets.FlameShare), Marks("Warder's Flame"));

                foreach (var step in With(RaidSets.Mark.Ice)) yield return step;
                Taken(500, ring[0]); wardSeen = 0; foreach (var step in Wait(.4f)) { wardSeen = Math.Max(wardSeen, FusionGameplay.BoonWardForTest); yield return step; }
                Check(Is(wardSeen, player.CurrentMaxHP * .08, .3), $"Warder of Ice: ward {wardSeen} of {player.CurrentMaxHP}");

                foreach (var step in With(RaidSets.Mark.Plan)) yield return step;
                var plan = Enumerable.Range(0, 8).Select(_ => Hit(ring[0])).ToArray();
                Check(plan.Count(one => Is(one, 120000, .01)) == 5 && Is(plan[0], 100000, .01) && Is(plan[7], 100000, .01), "Vitheo: " + string.Join(" ", plan));

                foreach (var step in With(RaidSets.Mark.Song)) yield return step;
                RaidSets.Verse("one"); RaidSets.Verse("two"); RaidSets.Verse("two"); RaidSets.Verse("three"); bool soon = RaidSets.SongForTest > 0f; RaidSets.Verse("one"); int sung = Hit(ring[0]);
                Check(!soon && Is(sung, 110000, .01), $"The Skald: a song after three different ones, {sung}");
                foreach (var step in With(RaidSets.Mark.Song)) yield return step;
                var cast = player.GetComponent<CastSpell>(); int heard = 0;
                foreach (var one in FusionGameplay.BoonKeystones()) { if (heard == 3) break; while (FusionGameplay.BoonBusyForTest) { Hold(); yield return null; } FusionGameplay.BoonReadyForTest(); if (reaver) FusionGameplay.BoonSoulsForTest(8); if (FusionGameplay.BoonCastForTest(one.Key)) heard++; foreach (var step in Wait(1.2f)) yield return step; }
                log($"  {heard} keystones cast in a row, song for {RaidSets.SongForTest:0.0} s more");
                Check(heard < 3 || RaidSets.SongForTest > 0f, "real keystones are verses");
                Check(boons.Count == 0, "nothing of these sets off a boon");

                // Five pieces of each tier.
                RaidSets.MarksForTest = null;
                string trigger = FusionGameplay.BoonKeystones().Select(one => one.Key).FirstOrDefault();
                foreach (var set in RaidSets.All)
                    for (int at = 1; at <= 10; at++)
                    {
                        Wearing(set.Set, 5, at);
                        RaidSets.NoCalmForTest = true;
                        foreach (var step in Wait(.55f)) yield return step;
                        Fresh();
                        FusionGameplay.BoonClearWardForTest();
                        var (kind, amount) = RaidSets.Version(set.Set, at);
                        string title = RaidSets.VersionName(set.Set, at), text = RaidSets.VersionText(set.Set, at);
                        Hit(ring[0]);
                        player.CurrentHP = player.CurrentMaxHP / 2; int from = player.CurrentHP, best = 0, highest = 0; bool surged = false, shielded = false; float slow = 1f;
                        void Watch() { best = Math.Max(best, FusionGameplay.BoonWardForTest); highest = Math.Max(highest, player.CurrentHP); surged |= RaidSets.SurgingForTest; shielded |= RaidSets.ShieldedForTest; slow = Mathf.Max(slow, RaidSets.SlowOf(ring[0].MyStats)); }
                        if (set.Set == Set.Forest) for (int i = 0; i < 5; i++) Poison(ring[0]);
                        else if (set.Set == Set.Moon) for (int i = 0; i < RaidSets.MoonNeeds(at); i++) RaidSets.KeystoneUsed(trigger);
                        else if (set.Set == Set.Winds) for (int i = 0; i < 4; i++) { Hit(ring[0], type: GameData.DamageType.Physical, critical: true); foreach (var step in Wait(.45f)) { Watch(); yield return step; } }
                        else for (int i = 0; i < 10; i++) { Taken(500, ring[0]); player.CurrentHP = Math.Max(player.CurrentHP, from); foreach (var step in Wait(.27f)) { Watch(); yield return step; } }
                        foreach (var step in Wait(kind == RaidSets.Rider.Burn ? 3.4f : kind == RaidSets.Rider.Again ? 1.4f : .5f)) { Watch(); yield return step; }
                        bool right = kind switch
                        {
                            RaidSets.Rider.Heal => highest > from, RaidSets.Rider.Ward => best > 0, RaidSets.Rider.Slow => slow > 1f, RaidSets.Rider.Burn => By(title).Count >= 3, RaidSets.Rider.Strike => By(title).Count >= 1 && By(title).Any(one => one.Amount >= 95000 * amount && one.Amount <= 210000 * amount),
                            RaidSets.Rider.Again => By("Bloom").Count >= 2 * ring.Count, RaidSets.Rider.Surge => surged, RaidSets.Rider.Shield => shielded, _ => true
                        };
                        if (kind == RaidSets.Rider.Start) right = set.Set == Set.Legion ? RaidSets.Valor >= 2 : true;
                        bool rode = kind == RaidSets.Rider.Start || kind == RaidSets.Rider.Wider || kind == RaidSets.Rider.More || RaidSets.Riders >= 1;
                        Check(right && rode && text.Length > 10, $"{title} ({set.Name}, Tier {at}): {text}");
                    }
                RaidSets.NoCalmForTest = false;
                var mixed = None(); mixed[0] = new[] { 10, 10, 9, 9, 9 }; RaidSets.PiecesForTest = mixed; RaidSets.ResetForTest();
                Check(RaidSets.WholeTier(Set.Forest) == 0 && RaidSets.TierOf(Set.Forest, 4) == 9, "mixed tiers keep the usual bonuses, without a tier's own");
                yield return null;
                foreach (var one in ring) one.MyNPC.CurrentAggroTarget = null;
                Done();
                yield return null;
                yield break;
            }

            if (part == "measure")
            {
                var before = player.MyInv.EquipmentSlots.Where(slot => slot != null).Select(slot => (slot, slot.MyItem, slot.Quantity)).ToArray();
                foreach (var slot in player.MyInv.EquipmentSlots.Where(slot => slot != null && !slot.CosmeticOnly))
                {
                    var piece = DungeonLoot.ContractPiece("PlaneOfBrax", slot.ThisSlotType, 10, player.CharacterClass, 5, DungeonLoot.PieceKind.Boss);
                    if (piece != null) { slot.MyItem = piece; slot.Quantity = 1; }
                }
                BossBoons.ExactForTest = false;
                void Again() { EquipmentEnchantments.Invalidate(); player.MyInv.UpdatePlayerInventory(); player.CalcStats(); }
                var configs = new List<(string Name, Action Put)> { ("no set", () => Wearing(Set.Forest, 0)) };
                void Mixed(Set? set, params RaidSets.Mark[] marks) { var worn = None(); if (set.HasValue) worn[(int)set.Value] = Enumerable.Repeat(10, 6).ToArray(); RaidSets.PiecesForTest = worn; RaidSets.RelicForTest = null; RaidSets.MarksForTest = marks.Select(mark => (mark, 3, 10)).ToArray(); RaidSets.ResetForTest(); }
                foreach (var mark in new[] { RaidSets.Mark.Rot, RaidSets.Mark.Echo, RaidSets.Mark.Frost, RaidSets.Mark.Inferno, RaidSets.Mark.Flame }) configs.Add((mark.ToString(), () => Mixed(null, mark)));
                configs.Add(("First Forest 6 with Rot and Rush", () => Mixed(Set.Forest, RaidSets.Mark.Rot, RaidSets.Mark.Rush)));
                configs.Add(("Four Winds 6 with Frost and Inferno", () => Mixed(Set.Winds, RaidSets.Mark.Frost, RaidSets.Mark.Inferno)));
                configs.Add(("Turning Moon 6 with Crescent and Zenith", () => Mixed(Set.Moon, RaidSets.Mark.Crescent, RaidSets.Mark.Zenith)));
                configs.Add(("Endless Legion 6 with Plan and Song", () => Mixed(Set.Legion, RaidSets.Mark.Plan, RaidSets.Mark.Song)));
                configs.Add(("no set, again", () => Mixed(null)));
                foreach (var (name, put) in configs)
                {
                    put(); yield return null; Again(); yield return null; Again();
                    Fresh();
                    FusionGameplay.BoonReadyForTest();
                    player.CurrentHP = player.CurrentMaxHP;
                    double all = 0, one = 0; int resets = 0;
                    RaidSets.RawForTest = RaidSets.MoreForTest = 0d;
                    var was = ring.ToDictionary(foe => foe, foe => foe.MyStats.CurrentHP);
                    int repeated = FusionGameplay.BoonRepeats; float end = Time.time + 16f, healAt = 0f, hurtAt = 0f; int turn = 0, casts = 0;
                    GameData.PlayerCombat.ForceAttackOn();
                    while (Time.time < end)
                    {
                        Hold();
                        if (!FusionGameplay.BoonBusyForTest)
                            for (int i = 0; i < keystones.Count; i++) if (FusionGameplay.BoonRecharge(keystones[(turn + i) % keystones.Count].Key) <= 0f && FusionGameplay.BoonCastForTest(keystones[(turn + i) % keystones.Count].Key)) { turn += i + 1; casts++; break; }
                        // Hurt now and then, and healed somewhat more than that.
                        if (Time.time >= hurtAt) { hurtAt = Time.time + .4f; Taken(500, ring[0]); }
                        if (Time.time >= healAt) { healAt = Time.time + 1.5f; player.CurrentHP = Mathf.RoundToInt(player.CurrentMaxHP * (name.StartsWith("Banner") ? .6f : 1f)); player.HealMe(player.CurrentMaxHP / 10); if (name.StartsWith("Banner")) player.CurrentHP = Mathf.RoundToInt(player.CurrentMaxHP * .6f); }
                        yield return null;
                        foreach (var foe in was.Keys.ToArray())
                        {
                            if (foe == null || !foe.Alive) { was.Remove(foe); continue; }
                            int lost = was[foe] - foe.MyStats.CurrentHP;
                            // Health worked out anew is no damage.
                            if (lost > Big / 4) resets++;
                            else if (lost > 0) { all += lost; if (foe == ring[0]) one += lost; }
                            if (foe.MyStats.CurrentHP < Big / 2) foe.MyStats.CurrentHP = Big;
                            was[foe] = foe.MyStats.CurrentHP;
                        }
                    }
                    GameData.PlayerCombat.ForceAttackOff();
                    // Against the character's own damage in the same fight, since two fights are never alike.
                    double extra = struck.Sum(hit => (double)hit.Amount), extraOne = struck.Where(hit => hit.Foe == ring[0]).Sum(hit => (double)hit.Amount), more = 1d + RaidSets.MoreForTest / Math.Max(1d, RaidSets.RawForTest);
                    double own = Math.Max(1d, (all - extra) / more), ownOne = Math.Max(1d, (one - extraOne) / more);
                    log($"  {name}: target {one / 16:N0} a second (sets add {one / ownOne - 1:0%}), all {all / 16:N0} (sets add {all / own - 1:0%}, of it {more - 1:0%} as stronger hits); {resets} resets; {casts} keystones and {FusionGameplay.BoonRepeats - repeated} repeated, max health {player.CurrentMaxHP}: {string.Join(", ", struck.GroupBy(hit => hit.Name).Select(group => $"{group.Key} {group.Count()}"))}");
                }
                foreach (var one in before) { one.slot.MyItem = one.MyItem; one.slot.Quantity = one.Quantity; }
                Again();
                Done();
                yield return null;
                yield break;
            }

            if (part != "legion")
            {
            // --- First Forest -----------------------------------------------------------------------------------------------------------
            void Tick(Character foe) => FusionGameplay.BoonTicksForTest(() => Hit(foe));
            Wearing(Set.Forest, 4);
            foreach (var step in Wait(.6f)) yield return step;
            Fresh();
            player.CurrentHP = player.CurrentMaxHP / 2;
            int low = player.CurrentHP;
            for (int i = 0; i < 4; i++) { Tick(ring[0]); Hit(ring[0]); }
            foreach (var step in Wait(.3f)) yield return step;
            bool early = struck.Count > 0;
            Tick(ring[0]);
            foreach (var step in Wait(.3f)) yield return step;
            Check(!early && By("Bloom").Count >= ring.Count && By("Bloom").Count(one => Is(one.Amount, 500000 * RaidSets.BloomShare)) >= ring.Count - 1 && player.CurrentHP > low && RaidSets.Twists == 0, $"First Forest, 4: the fifth seed blooms for a quarter of what planted it: {Say("Bloom")}, healed {player.CurrentHP - low}");
            Wearing(Set.Forest, 6);
            foreach (var step in Wait(.6f)) yield return step;
            Fresh();
            for (int i = 0; i < 5; i++) Tick(ring[0]);
            foreach (var step in Wait(.3f)) yield return step;
            int blooms = By("Bloom").Count;
            for (int i = 0; i < 4; i++) Tick(ring[1]);
            foreach (var step in Wait(.3f)) yield return step;
            Check(blooms >= ring.Count && Is(By("Bloom")[0].Amount, 500000 * RaidSets.BloomShareSix) && By("Bloom").Count >= 2 * ring.Count && RaidSets.Twists == 1, $"First Forest, 6: a stronger bloom, and it seeds the others: {Say("Bloom")}, {RaidSets.Twists} class gift");

            // --- Turning Moon ---------------------------------------------------------------------------------------------------------------
            IEnumerable<object> Cast(string key, Action<bool> done)
            {
                float limit = Time.time + 5f;
                while (FusionGameplay.BoonBusyForTest && Time.time < limit) { Hold(); yield return null; }
                FusionGameplay.BoonReadyForTest();
                if (reaver) { FusionGameplay.BoonSoulsForTest(8); FusionGameplay.BoonCorrupt(ring[0], 5); }
                Hold();
                bool cast = FusionGameplay.BoonCastForTest(key);
                yield return null;
                limit = Time.time + 6f;
                while (FusionGameplay.BoonBusyForTest && Time.time < limit) { Hold(); yield return null; }
                done(cast);
            }
            foreach (var one in keystones) { bool can = false; Fresh(); foreach (var step in Cast(one.Key, ok => can = ok)) yield return step; if (!can) continue; strike = one.Key; log($"  measuring with {one.Name}"); break; }
            if (strike != null)
            {
                foreach (int pieces in new[] { 4, 6 })
                {
                    Wearing(Set.Moon, pieces);
                    foreach (var step in Wait(1f)) yield return step;
                    var phases = new List<int>(); var repeats = new List<int>();
                    int from = FusionGameplay.BoonRepeats;
                    RaidSets.Twists = 0;
                    for (int i = 0; i < 6; i++)
                    {
                        Refill();
                        foreach (var step in Cast(strike, _ => { })) yield return step;
                        foreach (var step in Wait(.9f)) yield return step;
                        phases.Add(RaidSets.Phase); repeats.Add(FusionGameplay.BoonRepeats - from);
                    }
                    bool right = pieces == 4 ? repeats.Take(4).All(one => one == 0) && repeats[4] == 1 && repeats[5] == 1 && phases[4] == 0 : repeats.Take(4).All(one => one == 0) && repeats[4] == 1 && repeats[5] == 2 && phases[5] == 0;
                    Check(right && RaidSets.Twists == (pieces == 6 ? 1 : 0), $"Turning Moon, {pieces}: phases {string.Join(" ", phases)}, repeated {string.Join(" ", repeats)}");
                }
            }
            else log("  no keystone could be used");

            // --- Four Winds --------------------------------------------------------------------------------------------------------------------
            foreach (int pieces in new[] { 4, 6 })
            {
                Wearing(Set.Winds, pieces);
                RaidSets.NoCalmForTest = true;
                foreach (var step in Wait(.6f)) yield return step;
                Fresh();
                FusionGameplay.BoonClearOrbsForTest();
                int swing = 0, opening = 0, third = 0; float slow = 0f; int ward = 0;
                bool quiet = false;
                for (int i = 0; i < 4; i++)
                {
                    FusionGameplay.BoonClearWardForTest();
                    swing = Hit(ring[0], type: GameData.DamageType.Physical, critical: true);
                    if (i == 0) opening = swing;
                    // The lightning is a share of the hit that calls it, and critical hits differ.
                    if (i == 2) third = swing;
                    int seen = 0;
                    foreach (var step in Wait(i == 0 ? 3.3f : .6f)) { seen = Math.Max(seen, FusionGameplay.BoonWardForTest); yield return step; }
                    // An ordinary hit does not go on with the cycle.
                    if (i == 1) { int had = struck.Count; Hit(ring[0], type: GameData.DamageType.Physical); foreach (var step in Wait(.3f)) yield return step; quiet = struck.Count == had; }
                    if (i == 1) slow = RaidSets.SlowOf(ring[0].MyStats);
                    if (i == 3) ward = seen;
                }
                var burn = By("Burning Wind"); var storm = By("Storm Wind"); var last = By("Cataclysm");
                Check(quiet && burn.Count == 3 && Is(burn.Sum(one => one.Amount), opening * .4) && slow == RaidSets.CycleSlow && storm.Count == 3 && storm.All(one => one.Foe != ring[0] && Is(one.Amount, third * .3, .1)) && ward > 0,
                    $"Four Winds, {pieces}: from {opening}, {third}, {swing}: burn {Say("Burning Wind")}, slow {slow}, lightning {Say("Storm Wind")}, ward {ward} of {player.CurrentMaxHP}");
                Check(pieces == 4 ? last.Count == 0 && RaidSets.Twists == 0 : last.Count >= ring.Count && Is(last[0].Amount, swing * .7) && RaidSets.Twists == 1, $"Four Winds, {pieces}: cataclysm {Say("Cataclysm")}");
                RaidSets.NoCalmForTest = false;
                if (pieces == 6) continue;
                RaidSets.ResetForTest();
                Fresh();
                Hit(ring[0], type: GameData.DamageType.Physical);
                foreach (var step in Wait(.5f)) yield return step;
                Hit(ring[0], type: GameData.DamageType.Physical);
                foreach (var step in Wait(2.9f)) yield return step;
                bool one1 = By("Burning Wind").Count == 3 && By("Storm Wind").Count == 0 && RaidSets.SlowOf(ring[0].MyStats) == 1f;
                Hit(ring[0], type: GameData.DamageType.Physical);
                foreach (var step in Wait(.3f)) yield return step;
                Check(one1 && RaidSets.SlowOf(ring[0].MyStats) == RaidSets.CycleSlow, "without critical hits, one hit every 3 seconds goes on with the cycle");
            }

            }

            // --- Endless Legion ------------------------------------------------------------------------------------------------------------------
            foreach (int pieces in new[] { 4, 6 })
            {
                Wearing(Set.Legion, pieces);
                foreach (var step in Wait(.6f)) yield return step;
                Fresh();
                int swing = Hit(ring[0]);
                for (int i = 0; i < 32; i++) { Taken(500, ring[0]); if (i == 8) Check(RaidSets.Soldiers == 0 && RaidSets.Valor == 9, $"Endless Legion, {pieces}: {RaidSets.Valor} Valor, no soldier yet"); foreach (var step in Wait(.27f)) yield return step; }
                if (ring[0] != null) caster.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(ring[0].transform.position - caster.transform.position, Vector3.up));
                int most = RaidSets.Soldiers;
                var body = RaidSets.SoldierForTest; var shapes = body == null ? new Renderer[0] : body.GetComponentsInChildren<Renderer>();
                log($"  a soldier: {shapes.Length} parts, {shapes.Count(one => one.isVisible)} in view, {(shapes.Length > 0 ? shapes[0].bounds.ToString() : "")}, {(body == null ? 0f : Vector3.Distance(body.transform.position, ring[0].transform.position)):0.0} m from its enemy; player {caster.transform.position}, camera {Camera.main?.transform.position}");
                foreach (var step in Wait(2.5f)) yield return step;
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-raidset-legion{pieces}.png"));
                yield return new WaitForSecondsRealtime(.4f);
                Check(most == (pieces == 4 ? 1 : 3) && By("Spectral Soldier").Count >= 2 && By("Spectral Soldier").All(one => Is(one.Amount, swing * RaidSets.SoldierShare)), $"Endless Legion, {pieces}: {most} soldiers, {Say("Spectral Soldier")} from {swing}");
                Check(shapes.Length > 0 && shapes.All(one => one.bounds.size.magnitude < 8f && one.bounds.SqrDistance(body.transform.position) < 9f), "a soldier is as large as the character");
                if (pieces != 6) continue;
                player.CurrentHP = player.CurrentMaxHP;
                Taken(1000000, ring[0], deadly: true);
                int kept = player.CurrentHP;
                yield return null;
                Check(caster.Alive && Is(kept, player.CurrentMaxHP / 4.0) && RaidSets.Soldiers == 0, $"they take a killing blow: {kept} of {player.CurrentMaxHP} health left, {RaidSets.Soldiers} soldiers");
                player.CurrentHP = player.CurrentMaxHP;
            }

            if (part == "legion") { Done(); yield break; }

            // --- Relics -------------------------------------------------------------------------------------------------------------------------------
            Bearing(Set.Forest, 5);
            foreach (var step in Wait(.6f)) yield return step;
            Fresh();
            player.CurrentHP = player.CurrentMaxHP;
            player.HealMe(1000);
            double kept1 = RaidSets.Heart;
            for (int i = 0; i < 60; i++) player.HealMe(player.CurrentMaxHP);
            double full = RaidSets.Heart;
            Hit(ring[0]);
            foreach (var step in Wait(.3f)) yield return step;
            bool waits = keystones.Count == 0 || By("Heart of the First Tree").Count == 0;
            if (strike != null) { RaidSets.KeystoneUsed(strike); Hit(ring[0]); }
            foreach (var step in Wait(.3f)) yield return step;
            Check(kept1 > 0 && Is(full, player.CurrentMaxHP * .4) && waits && By("Heart of the First Tree").Count == 1 && Is(By("Heart of the First Tree")[0].Amount, full * RaidSets.HeartPower) && RaidSets.Heart == 0, $"Heart of the First Tree: keeps {kept1:0}, at most {full:0} of {player.CurrentMaxHP}, and deals {Say("Heart of the First Tree")}");

            if (keystones.Count > 1)
            {
                Bearing(Set.Moon, 5);
                foreach (var step in Wait(.6f)) yield return step;
                foreach (var one in keystones) FusionGameplay.BoonCooldownForTest(one.Key, 40f);
                RaidSets.KeystoneUsed(keystones[0].Key);
                foreach (var step in Wait(.3f)) yield return step;
                float own = FusionGameplay.BoonRecharge(keystones[0].Key), others = keystones.Skip(1).Max(one => FusionGameplay.BoonRecharge(one.Key));
                foreach (var one in keystones) FusionGameplay.BoonCooldownForTest(one.Key, 40f);
                RaidSets.KeystoneUsed(keystones[0].Key);
                foreach (var step in Wait(.3f)) yield return step;
                float later = keystones.Skip(1).Max(one => FusionGameplay.BoonRecharge(one.Key));
                Check(own > 30f && others <= 0f && later > 30f, $"Tidebound Hourglass: the others wait {others:0.#} s, the one used {own:0.#} s, and it needs time itself ({later:0.#})");
                FusionGameplay.BoonReadyForTest();
            }

            Bearing(Set.Winds, 5);
            BossBoons.ExactForTest = false;
            foreach (var step in Wait(.3f)) yield return step;
            void Resist(string name, int amount) { foreach (var field in resists.Where(field => field.Name.EndsWith(name))) field.SetValue(ring[0].MyStats, Convert.ChangeType(amount, field.FieldType)); }
            double Mean(GameData.DamageType type) { Fresh(); foreach (string one in new[] { "MR", "PR", "VR" }) Resist(one, 60); double sum = 0; for (int i = 0; i < 60; i++) { int was = ring[0].MyStats.CurrentHP; ring[0].MagicDamageMe(100000, true, type, caster, 0f, 100000); sum += was - ring[0].MyStats.CurrentHP; } return sum / 60; }
            double with = Mean(GameData.DamageType.Magic);
            RaidSets.RelicForTest = null; RaidSets.ResetForTest();
            yield return null;
            double without = Mean(GameData.DamageType.Magic);
            BossBoons.ExactForTest = true;
            Check(with > without * 1.4, $"Prism of Four Winds: a spell on an enemy strong against it deals {with:0}, without it {without:0}");
            Bearing(Set.Winds, 5);
            foreach (var step in Wait(.3f)) yield return step;
            Fresh();
            int more5 = Hit(ring[0]);
            Check(Is(more5, 110000, .01), $"and 10% more damage ({more5})");

            Bearing(Set.Legion, 5);
            foreach (var step in Wait(.3f)) yield return step;
            Fresh();
            player.CurrentHP = player.CurrentMaxHP; int calm = Hit(ring[0]);
            player.CurrentHP = Mathf.RoundToInt(player.CurrentMaxHP * .65f); int hurt = Hit(ring[0]);
            player.CurrentHP = Mathf.RoundToInt(player.CurrentMaxHP * .1f); int desperate = Hit(ring[0]);
            player.CurrentHP = player.CurrentMaxHP;
            Check(Is(calm, 100000, .01) && Is(hurt, 115000, .01) && Is(desperate, 130000, .01), $"Banner of the Last Stand: {calm} at full health, {hurt} at 65%, {desperate} near death");
            // A class without keystones: its spells do it instead.
            RaidSets.BareForTest = true;
            Wearing(Set.Moon, 4);
            foreach (var step in Wait(.6f)) yield return step;
            Fresh();
            for (int i = 0; i < 5; i++) { Hit(ring[0]); foreach (var step in Wait(1.1f)) yield return step; }
            Check(By("Turning Moon").Count == 1 && Is(By("Turning Moon")[0].Amount, 100000) && RaidSets.Phase == 0, $"without keystones, the fifth spell strikes twice: {Say("Turning Moon")}");
            Bearing(Set.Moon, 5);
            foreach (var step in Wait(.6f)) yield return step;
            Fresh();
            int most2 = player.GetCurrentMaxMana(), dry = player.CurrentMana = most2 / 10;
            Hit(ring[0]); int filled = player.CurrentMana;
            player.CurrentMana = dry; Hit(ring[0]);
            Check(Is(filled - dry, most2 * .3, .2) && player.CurrentMana < filled, $"and the Hourglass restores mana once: {dry} to {filled} of {most2}");
            RaidSets.BareForTest = false;
            Check(boons.Count == 0, "nothing a set deals sets off a boon");

            foreach (var one in ring) { one.MyNPC.CurrentAggroTarget = null; }
            Done();
            yield return null;
        }
    }
}

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        // An average swing with a weapon of 300 and a cast of a spell of 1000, both criticals, health, mana and armor.
        internal static float[] PowerForTest(Stats player, Stats foe)
        {
            var dice = UnityEngine.Random.state;
            UnityEngine.Random.InitState(7);
            double swing = 0; for (int i = 0; i < 4000; i++) swing += Math.Max(0, NativeMeleeSwing(player, 300, foe.Level, foe, 0));
            UnityEngine.Random.state = dice;
            var spell = ScriptableObject.CreateInstance<Spell>();
            spell.Type = Spell.SpellType.Damage; spell.TargetDamage = 1000;
            float cast = NativeDamageBeforeAtlas(spell, player);
            UnityEngine.Object.Destroy(spell);
            return new[] { (float)(swing / 4000), CriticalChanceSheet.Melee(player), cast, CriticalChanceSheet.DirectSpell(player), player.CurrentMaxHP, player.GetCurrentMaxMana(), (float)player.CurrentAC };
        }
    }
}
