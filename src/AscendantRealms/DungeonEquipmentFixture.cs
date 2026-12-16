#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class DungeonLoot
    {
        internal static Item KrakengardFixtureDrop(string npcName, int tier, int entry)
        {
            int family = Array.FindIndex(Krakengard.Families, source => source.Name == npcName);
            return family < 0 ? null : Drop(Krakengard, family, tier, entry);
        }
    }

    internal static partial class KrakengardFixture
    {
        private static void VerifyTieredFusionGrowth(Stats player, Action<string> log)
        {
            var inv = player.MyInv;
            var donors = inv.StoredSlots.Where(slot => slot && !slot.TrashSlot && slot != GameData.ItemOnCursor).Take(5).ToArray();
            var stored = inv.EquipmentSlots.Concat(donors).Select(slot => (Slot: slot, slot.MyItem, slot.Quantity)).ToArray();
            var slotKind = AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType");
            bool combat = GameData.InCombat;
            var window = GameData.ItemInfoWindow;
            var close = AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "CloseItemWindow");
            void Refresh() { inv.UpdatePlayerInventory(); player.CalcStats(); }
            int[] ReadAttributes() => new[] { inv.ItemStr, inv.ItemEnd, inv.ItemDex, inv.ItemAgi, inv.ItemInt, inv.ItemWis, inv.ItemCha };
            int[] ReadSheet() => new[] { player.GetCurrentStr(), player.GetCurrentEnd(), player.GetCurrentDex(), player.GetCurrentAgi(),
                player.GetCurrentInt(), player.GetCurrentWis(), player.GetCurrentCha() };
            int[] Values(Item item) => new[] { item.Str, item.End, item.Dex, item.Agi, item.Int, item.Wis, item.Cha };
            try
            {
                GameData.InCombat = false;
                foreach (var entry in stored) (entry.Slot.MyItem, entry.Slot.Quantity) = (inv.Empty, 1);
                Refresh();
                var baseline = ReadAttributes();
                Func<int, int, int, Item>[] dungeons = { DungeonLoot.Drop, DungeonLoot.DropTomb, DungeonLoot.DropBonepits };
                foreach (var drop in dungeons)
                foreach (int tier in new[] { 1, 10 })
                {
                    var entries = Enumerable.Range(0, 9).Select(entry => drop(0, tier, entry)).Where(item => item).ToArray();
                    var weapon = entries.First(item => item.WeaponDmg > 0);
                    var armor = entries.First(item => item.RequiredSlot is Item.SlotType.Head or Item.SlotType.Chest or Item.SlotType.Foot
                        or Item.SlotType.Arm or Item.SlotType.Leg);
                    var accessory = entries.First(item => item.RequiredSlot is Item.SlotType.Ring or Item.SlotType.Neck);
                    foreach (var item in new[] { weapon, armor, accessory })
                    {
                        var slot = item == weapon ? inv.MH : inv.EquipmentSlots.First(candidate => slotKind(candidate) == item.RequiredSlot);
                        var native = Values(item);
                        int[] prior = null, baseSheet = null;
                        int priorDamage = 0;
                        slot.MyItem = item;
                        for (int rank = 0; rank <= EquipmentFusion.MaxRank; rank++)
                        {
                            int quality = EquipmentFusion.StandardQuality(rank);
                            slot.Quantity = quality;
                            Refresh();
                            var current = ReadAttributes().Select((value, i) => value - baseline[i]).ToArray();
                            if (!current.SequenceEqual(native.Select(value => item.CalcStat(value, quality))) || rank > 0
                                && current.Where((value, i) => native[i] > 0 && value <= prior[i] || native[i] == 0 && value != 0).Any())
                                throw new InvalidOperationException($"{item.ItemName} +{rank} did not feed rising primary attributes to equipped stats.");
                            if ((rank == 5 || rank == 10) && current.Where((value, i) => native[i] >= 20
                                && value < native[i] + Math.Floor(native[i] * (rank == 5 ? .25 : .575) + .5)).Any())
                                throw new InvalidOperationException($"{item.ItemName} +{rank} fell below proportional primary-stat growth.");
                            if (item == weapon && (inv.MHDmg != item.CalcDmg(item.WeaponDmg, quality) || rank > 0 && inv.MHDmg <= priorDamage))
                                throw new InvalidOperationException($"{item.ItemName} +{rank} did not raise equipped weapon damage.");
                            if (rank == 0) baseSheet = ReadSheet();
                            prior = current;
                            priorDamage = inv.MHDmg;
                        }
                        if (!ReadSheet().Where((value, i) => native[i] > 0 && value > baseSheet[i]).Any())
                            throw new InvalidOperationException($"{item.ItemName} never raised a visible primary attribute.");
                        slot.MyItem = inv.Empty;
                        slot.Quantity = 1;
                    }
                    Refresh();
                    log($"PASS {weapon.ItemName}, {armor.ItemName}, and {accessory.ItemName} handed their upgraded attributes and weapon damage to the real inventory at every rank.");
                }

                var sword = DungeonLoot.Drop(0, 1, 0);
                int strengthAtFive = sword.CalcStat(50, EquipmentFusion.StandardQuality(5));
                int strengthAtTen = sword.CalcStat(50, EquipmentFusion.StandardQuality(10));
                if (strengthAtFive < 63 || strengthAtTen < 79)
                    throw new InvalidOperationException($"50 raw Strength reached only {strengthAtFive} at +5 and {strengthAtTen} at +10.");
                log($"PASS 50 raw Strength reached {strengthAtFive} at +5 and {strengthAtTen} at +10.");
                inv.MH.MyItem = sword;
                inv.MH.Quantity = 1;
                Refresh();
                int baseDamage = inv.MHDmg;
                for (int rank = 1; rank <= EquipmentFusion.MaxRank; rank++)
                {
                    int before = inv.MHDmg;
                    foreach (var donor in donors.Take(EquipmentFusion.CopiesRequired(inv.MH.Quantity)))
                        (donor.MyItem, donor.Quantity) = (sword, inv.MH.Quantity);
                    var fusion = EquipmentFusion.Review(inv, inv.MH);
                    if (fusion == null || !fusion.Commit(inv) || EquipmentFusion.RankOf(inv.MH.Quantity) != rank || inv.MHDmg <= before)
                        throw new InvalidOperationException($"Fusing the equipped sword to +{rank} did not increase actual equipped damage.");
                }
                close.Invoke(window, null);
                window.DisplayItem(sword, new Vector2(Screen.width * .4f, Screen.height * .6f), inv.MH.Quantity, inv);
                Canvas.ForceUpdateCanvases();
                var damageText = (TMP_Text)AccessTools.Field(typeof(ItemInfoWindow), "DMGNum").GetValue(window);
                var strengthText = (TMP_Text)AccessTools.Field(typeof(ItemInfoWindow), "Str").GetValue(window);
                damageText.ForceMeshUpdate();
                strengthText.ForceMeshUpdate();
                if (!int.TryParse(damageText.GetParsedText().Trim(), out int shown) || shown != inv.MHDmg)
                    throw new InvalidOperationException($"The +10 damage tooltip showed '{damageText.text}', equipped damage was {inv.MHDmg}.");
                if (!int.TryParse(strengthText.GetParsedText().Trim(), out int strength) || strength != inv.ItemStr - baseline[0])
                    throw new InvalidOperationException($"The +10 Strength tooltip showed '{strengthText.text}', equipped Strength was {inv.ItemStr - baseline[0]}.");
                log($"PASS Real equipped fusion Base to +10 raised {sword.ItemName} from {baseDamage} to {shown} damage and {sword.Str} to {strength} Strength; the item tooltip agreed.");
            }
            finally
            {
                close.Invoke(window, null);
                foreach (var entry in stored) (entry.Slot.MyItem, entry.Slot.Quantity) = (entry.MyItem, entry.Quantity);
                GameData.InCombat = combat;
                Refresh();
            }
        }

        private static List<Item> KrakenEquipmentCatalog(Dictionary<int, Item[]> liveGear, Action<string> log)
        {
            var catalog = new HashSet<Item>(liveGear.SelectMany(pair => pair.Value));
            int liveCount = catalog.Count;
            var templates = Resources.FindObjectsOfTypeAll<SpawnPoint>()
                .Where(spawn => spawn && spawn.gameObject.scene.name == "Krakengard")
                .SelectMany(spawn => (spawn.CommonSpawns ?? new List<GameObject>()).Concat(spawn.RareSpawns ?? new List<GameObject>()))
                .Where(prefab => prefab).Distinct()
                .Select(prefab => (Npc: prefab.GetComponent<NPC>(), Loot: prefab.GetComponent<LootTable>()))
                .Where(pair => pair.Npc && pair.Loot);
            foreach (var pair in templates)
            {
                int count = DungeonLoot.Sources(pair.Loot).Length;
                for (int tier = 1; tier <= 10; tier++)
                for (int entry = 0; entry < count; entry++)
                {
                    var item = DungeonLoot.KrakengardFixtureDrop(pair.Npc.NPCName, tier, entry);
                    if (item != null) catalog.Add(item);
                }
            }
            log($"PASS Loaded {liveCount} live loot entries and {catalog.Count - liveCount} additional entries from native spawn templates.");
            return catalog.OrderBy(item => item.Id, StringComparer.Ordinal).ToList();
        }

        private static IEnumerable<object> VerifyDungeonEquipment(Stats player, NPC[] enemies, List<Item> gear,
            Action<string> log, bool tomb, bool bonepits = false)
        {
            var inv = GameData.PlayerInv;
            var slots = inv.EquipmentSlots.Select(slot => (Slot: slot, Item: slot.MyItem, Quality: slot.Quantity)).ToArray();
            var slotKind = AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType");
            var caster = player.Myself;
            int hp = player.CurrentHP, mana = player.CurrentMana;
            bool invulnerable = caster.Invulnerable;
            var targetBefore = GameData.PlayerControl.CurrentTarget;
            var monitor = new Harmony("atlas.fixture.dungeon-equipment");
            string dungeon = bonepits ? "The Bonepits" : tomb ? "Island Tomb" : "Old Krakengard";
            string targetName = tomb || bonepits ? "A Brittle Skeleton" : "Molorai Militia Warrior";
            string bossWeaponPrefix = bonepits ? "ar_bpt_0_1_0_" : tomb ? "ar_itb_0_1_0_" : "ar_krk_0_1_0_";
            var matched = new int[15];
            int weapons = 0, instruments = 0;
            string[] names = { "HP", "AC", "mana", "Strength", "Endurance", "Dexterity", "Agility", "Intelligence",
                "Wisdom", "Charisma", "Resonance", "Magic resistance", "Elemental resistance", "Poison resistance", "Void resistance" };
            int[] ReadGearStats() => new[] { inv.ItemHP, inv.ItemAC, inv.ItemMana, inv.ItemStr, inv.ItemEnd,
                inv.ItemDex, inv.ItemAgi, inv.ItemInt, inv.ItemWis, inv.ItemCha, inv.ItemRes, inv.ItemMR, inv.ItemER, inv.ItemPR, inv.ItemVR };
            int[] ReadSheet() => new[] { player.CurrentMaxHP, player.GetCurrentAC(), player.GetCurrentMaxMana(),
                player.GetCurrentStr(), player.GetCurrentEnd(), player.GetCurrentDex(), player.GetCurrentAgi(),
                player.GetCurrentInt(), player.GetCurrentWis(), player.GetCurrentCha(), player.GetCurrentRes(),
                player.GetCurrentMR(), player.GetCurrentER(), player.GetCurrentPR(), player.GetCurrentVR() };
            void Refresh()
            {
                inv.UpdatePlayerInventory();
                player.CalcStats();
            }
            ItemIcon SlotFor(Item item) => item.RequiredSlot is Item.SlotType.Primary or Item.SlotType.PrimaryOrSecondary
                ? inv.MH : item.RequiredSlot == Item.SlotType.Secondary ? inv.OH
                : slots.Select(entry => entry.Slot).First(slot => slotKind(slot) == item.RequiredSlot);

            try
            {
                caster.Invulnerable = true;
                GameData.PlayerControl.CurrentTarget = null;
                foreach (var entry in slots) { entry.Slot.MyItem = inv.Empty; entry.Slot.Quantity = 1; }
                Refresh();
                var bareStats = ReadGearStats();
                var bareSheet = ReadSheet();
                float bareHarmony = inv.ItemHarmony, bareDissonance = inv.ItemDiss;
                for (int i = 0; i < gear.Count; i++)
                {
                    if (i % 40 == 0) yield return null;
                    var item = gear[i];
                    var slot = SlotFor(item);
                    slot.MyItem = item;
                    slot.Quantity = 1;
                    Refresh();
                    var expected = new[] { item.CalcACHPMC(item.HP, 1), item.CalcAC(item.AC, 1), item.CalcACHPMC(item.Mana, 1),
                        item.CalcStat(item.Str, 1), item.CalcStat(item.End, 1), item.CalcStat(item.Dex, 1), item.CalcStat(item.Agi, 1),
                        item.CalcStat(item.Int, 1), item.CalcStat(item.Wis, 1), item.CalcStat(item.Cha, 1), item.CalcRes(item.Res, 1),
                        item.CalcResists(item.MR, 1), item.CalcResists(item.ER, 1), item.CalcResists(item.PR, 1), item.CalcResists(item.VR, 1) };
                    var actual = ReadGearStats();
                    var sheet = ReadSheet();
                    for (int stat = 0; stat < expected.Length; stat++)
                    {
                        if (actual[stat] - bareStats[stat] != expected[stat])
                            throw new InvalidOperationException($"{item.ItemName} {names[stat]} inventory contribution was {actual[stat] - bareStats[stat]}, expected {expected[stat]}.");
                        if (expected[stat] > 0 && sheet[stat] < bareSheet[stat])
                            throw new InvalidOperationException($"{item.ItemName} lowered {names[stat]} on the stat sheet.");
                        if (expected[stat] > 0 && sheet[stat] > bareSheet[stat]) matched[stat]++;
                    }
                    if (item.WeaponDmg > 0)
                    {
                        bool primary = slot == inv.MH;
                        if ((primary ? inv.MHDmg : inv.OHDmg) != item.CalcDmg(item.WeaponDmg, 1)
                            || !Mathf.Approximately(primary ? inv.MHDelay : inv.OHDelay, item.WeaponDly))
                            throw new InvalidOperationException($"{item.ItemName} did not feed native weapon damage or delay.");
                        weapons++;
                    }
                    if (item.Instrument)
                    {
                        if (!Mathf.Approximately(inv.ItemHarmony - bareHarmony, item.HarmonyMod)
                            || !Mathf.Approximately(inv.ItemDiss - bareDissonance, item.DissonanceMod))
                            throw new InvalidOperationException($"{item.ItemName} did not apply native instrument modifiers.");
                        instruments++;
                    }
                    slot.MyItem = inv.Empty;
                }
                Refresh();
                if (!ReadGearStats().SequenceEqual(bareStats) || !ReadSheet().SequenceEqual(bareSheet))
                    throw new InvalidOperationException($"Stats did not return to baseline after removing {dungeon} equipment.");
                log($"PASS Equipped {gear.Count} relics individually. Exact inventory contributions matched for {names.Length} stats.");
                log($"PASS {weapons} weapons supplied their listed native damage and delay; {instruments} instruments applied harmony and dissonance.");
                log("SHEET " + string.Join(", ", matched.Select((count, i) => $"{names[i]} rose on {count} items")));

                var combat = GameData.PlayerCombat;
                var target = enemies.Where(npc => npc && npc.NPCName == targetName)
                    .Select(npc => npc.GetComponent<Character>())
                    .Where(character => character && character.isActiveAndEnabled && character.Alive && character.MyStats.CurrentHP > 0)
                    .OrderBy(character => enemies.Count(other => other && other.transform != character.transform
                        && Vector3.SqrMagnitude(other.transform.position - character.transform.position) < 144f))
                    .First();
                measuredFoe = target;
                foreach (string method in new[] { "DamageMe", "MagicDamageMe" })
                    monitor.Patch(AccessTools.Method(typeof(Character), method),
                        prefix: new HarmonyMethod(typeof(KrakengardFixture), nameof(BeforePartyHit)),
                        postfix: new HarmonyMethod(typeof(KrakengardFixture), nameof(AfterPartyHit)));
                var melee = gear.First(item => item.Id.StartsWith(bossWeaponPrefix, StringComparison.Ordinal));
                var wand = gear.First(item => item.IsWand && item.Id.Split('_')[3] == "1");
                var bow = gear.First(item => item.IsBow && item.Id.Split('_')[3] == "1");
                var attack = AccessTools.Method(typeof(PlayerCombat), "PerformAttacks");
                var wandAttack = AccessTools.Method(typeof(PlayerCombat), "DoWandAttack");
                var checkRange = AccessTools.Method(typeof(PlayerCombat), "CheckForRange");
                foreach (var item in new[] { melee, wand, bow })
                {
                    inv.MH.MyItem = item;
                    inv.MH.Quantity = 1;
                    Refresh();
                    GameData.PlayerControl.CurrentTarget = target;
                    int range = item.IsWand ? item.WandRange : item.IsBow ? item.BowRange : 0;
                    if ((item.IsWand || item.IsBow) && range <= 0)
                        throw new InvalidOperationException($"{item.ItemName} has no ranged reach.");
                    float standDistance = range > 0 ? Math.Min(4f, range * .55f) : 1.4f;
                    if (!PartyStand(caster, target.transform.position, target, standDistance))
                        throw new InvalidOperationException("No approach to the native weapon test target.");
                    yield return new WaitForFixedUpdate();
                    HitSources.Clear();
                    for (int attempt = 0; attempt < 8 && !HitSources.Contains(caster); attempt++)
                    {
                        target.MyStats.CurrentHP = target.MyStats.CurrentMaxHP;
                        if (!PartyStand(caster, target.transform.position, target, standDistance)) continue;
                        var forward = Vector3.ProjectOnPlane(target.transform.position - combat.transform.position, Vector3.up);
                        if (forward.sqrMagnitude > .01f) combat.transform.rotation = Quaternion.LookRotation(forward);
                        if (item.IsBow && (bool)checkRange.Invoke(combat, new object[] { false, true, target }))
                            combat.DoBowAttack(target, 0);
                        else if (item.IsWand && (bool)checkRange.Invoke(combat, new object[] { true, false, target }))
                            wandAttack.Invoke(combat, new object[] { target });
                        else attack.Invoke(combat, new object[] { target, 0, true });
                        yield return new WaitForSecondsRealtime(1.05f);
                    }
                    if (!HitSources.Contains(caster))
                        throw new InvalidOperationException($"{item.ItemName} did not land an attack through the native weapon method.");
                    log($"PASS Native {(item.IsBow ? "bow" : item.IsWand ? "wand" : "melee")} attack with {item.ItemName} damaged {targetName}.");
                }
                // Force a successful roll in the fixture while keeping the real proc and native damage pipeline.
                var proc = melee.WeaponProcOnHit;
                if (!DungeonLoot.IsProc(proc) || melee.WeaponProcChance <= 0f)
                    throw new InvalidOperationException($"{melee.ItemName} had no assigned proc.");
                observedRelicProc = proc;
                observedRelicDamage = 0;
                monitor.Patch(AccessTools.Method(typeof(SpellVessel), "ResolveSpell"),
                    prefix: new HarmonyMethod(typeof(KrakengardFixture), nameof(BeforeRelicProc)),
                    postfix: new HarmonyMethod(typeof(KrakengardFixture), nameof(AfterRelicProc)));
                inv.MH.MyItem = melee;
                Refresh();
                var native = AccessTools.Method(typeof(Stats), "CheckProc", new[] { typeof(Item), typeof(Character) });
                float listedChance = melee.WeaponProcChance;
                try
                {
                    melee.WeaponProcChance = 100f;
                    for (int attempt = 0; attempt < 4 && observedRelicDamage == 0; attempt++)
                    {
                        target.MyStats.CurrentHP = target.MyStats.CurrentMaxHP;
                        native.Invoke(player, new object[] { melee, target });
                        yield return new WaitForSecondsRealtime(1.7f);
                    }
                }
                finally { melee.WeaponProcChance = listedChance; }
                int forecast = FusionGameplay.CurrentItemProcDamage(proc, player);
                if (observedRelicDamage <= 0 || observedRelicDamage > forecast * 3)
                    throw new InvalidOperationException($"{proc.SpellName} produced {observedRelicDamage} damage at preview {forecast}.");
                log($"PASS Forced native roll for {proc.SpellName} dealt {observedRelicDamage} damage (base {proc.TargetDamage}; listed chance {listedChance:0.#}%).");
            }
            finally
            {
                monitor.UnpatchSelf();
                measuredFoe = null;
                HitSources.Clear();
                observedRelicProc = null;
                GameData.PlayerCombat.ForceAttackOff();
                GameData.PlayerControl.CurrentTarget = targetBefore;
                foreach (var entry in slots) { entry.Slot.MyItem = entry.Item; entry.Slot.Quantity = entry.Quality; }
                caster.Invulnerable = invulnerable;
                Refresh();
                player.CurrentHP = Math.Min(hp, player.CurrentMaxHP);
                player.CurrentMana = Math.Min(mana, player.GetCurrentMaxMana());
            }
        }
    }
}
#endif
