#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal static partial class DungeonLoot
    {
        internal static IEnumerable<Item> BossEffectSamples(int tier) =>
            Tables.SelectMany(table => Enumerable.Range(0, table.Families.Length).Where(family => table.Families[family].Boss)
                .SelectMany(family => Enumerable.Range(0, 10).Select(entry => Drop(table, family, tier, entry))));
    }

    internal sealed partial class FusionGameplay
    {
        internal static IEnumerable<object> VerifyEquipmentEffectScaling(Stats player, NPC[] enemies, Action<string> log)
        {
            var game = active ?? throw new InvalidOperationException("Spell mastery is unavailable.");
            game.GetLedger(player);
            var caster = player.Myself;
            var target = enemies.First(npc => npc && npc.enabled && npc.NPCName == "Molorai Militia Warrior"
                && npc.GetComponent<Character>().Alive).GetComponent<Character>();
            var inventory = player.MyInv;
            var slots = inventory.EquipmentSlots.Select(slot => (Slot: slot, slot.MyItem, slot.Quantity)).ToArray();
            var slotKind = AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType");
            var original = game.currentMastery;
            bool originalPending = game.spellExperienceScrollPending;
            bool originalInvulnerability = caster.Invulnerable, targetInvulnerability = target.Invulnerable;
            int targetHP = target.MyStats.CurrentHP, targetMax = target.MyStats.CurrentMaxHP;
            var start = AccessTools.DeclaredMethod(typeof(CastSpell), "StartSpellFromProc",
                new[] { typeof(Spell), typeof(Stats), typeof(float), typeof(bool), typeof(float) });
            var resolve = AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell");
            var assigned = AccessTools.Field(typeof(SpellVessel), "spell");
            var buffFields = new (string Name, string Stat, Func<Spell, int> Read)[]
            {
                ("AC", "seAC", spell => spell.AC), ("HP", "seHP", spell => spell.HP),
                ("Wisdom", "seWis", spell => spell.Wis), ("Endurance", "seEnd", spell => spell.End),
                ("Magic resist", "seMR", spell => spell.MR), ("Elemental resist", "seER", spell => spell.ER),
                ("Poison resist", "sePR", spell => spell.PR), ("Void resist", "seVR", spell => spell.VR),
                ("Thorns damage", "seDS", spell => spell.DamageShield), ("Attack bonus", "seAtkMod", spell => spell.AtkRollModifier)
            };
            var window = GameData.ItemInfoWindow;
            var close = AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "CloseItemWindow");
            var panel = (GameObject)AccessTools.Field(typeof(ItemInfoWindow), "ParentWindow").GetValue(window);
            NPC enemy = target.MyNPC;
            bool enemyEnabled = enemy.enabled;

            void Check(bool success, string message)
            {
                if (!success) throw new InvalidOperationException(message);
            }

            void Fire(Spell spell)
            {
                GameData.PlayerControl.CurrentTarget = target;
                Check((bool)start.Invoke(caster.MySpells, new object[] { spell, target.MyStats, 1f, false, 1f }),
                    "The native proc cast could not start.");
                var vessel = UnityEngine.Object.FindObjectsOfType<SpellVessel>()
                    .First(effect => ReferenceEquals(assigned.GetValue(effect), spell));
                try { resolve.Invoke(vessel, null); }
                finally { UnityEngine.Object.Destroy(vessel.gameObject); }
            }

            Item[] Gear(int tier) => DungeonLoot.BossEffectSamples(tier)
                .Where(item => item && item.Classes.Contains(player.CharacterClass)).Distinct().ToArray();

            var gear = new[] { Gear(1), Gear(2) };
            foreach (var tierGear in gear)
                log($"CANDIDATES {tierGear.Length} pieces · {string.Join(", ", tierGear.Where(item => item.WornEffect).Select(item => item.WornEffect.SpellName).Distinct())} · {tierGear.SelectMany(ItemProcSpells).Count(proc => proc.TargetDamage > 0)} damage procs.");
            var worn = (from low in gear[0]
                        where low.RequiredSlot is not (Item.SlotType.Primary or Item.SlotType.PrimaryOrSecondary or Item.SlotType.Secondary)
                        && low.WornEffect
                        from high in gear[1]
                        where high.RequiredSlot is not (Item.SlotType.Primary or Item.SlotType.PrimaryOrSecondary or Item.SlotType.Secondary)
                        && high.WornEffect
                        && DungeonWornEffects.MasteryKey(low.WornEffect) == DungeonWornEffects.MasteryKey(high.WornEffect)
                        from field in buffFields
                        where field.Read(low.WornEffect) >= 2 && field.Read(high.WornEffect) > field.Read(low.WornEffect)
                        orderby field.Name != "AC"
                        select (low, high, field)).First();
            var nativeBuffStat = AccessTools.Field(typeof(Stats), worn.field.Stat);
            log($"WORN PAIR {worn.low.ItemName} and {worn.high.ItemName} · {worn.field.Name}.");
            var weapon = (from low in gear[0]
                          where low.RequiredSlot is Item.SlotType.Primary or Item.SlotType.PrimaryOrSecondary
                          from lowProc in ItemProcSpells(low)
                          where lowProc.TargetDamage > 0 && !lowProc.StatusEffectToApply && IsDamageSpell(lowProc)
                          let lowKind = DungeonWeaponProcs.TryGet(lowProc, out var effect) ? effect.Kind : (DungeonWeaponProcs.Effect?)null
                          from high in gear[1]
                          where high.RequiredSlot is Item.SlotType.Primary or Item.SlotType.PrimaryOrSecondary
                          from highProc in ItemProcSpells(high)
                          where highProc.TargetDamage >= lowProc.TargetDamage * 1.4f && highProc.MyDamageType == lowProc.MyDamageType
                            && !highProc.StatusEffectToApply && IsDamageSpell(highProc)
                          let matchingKind = DungeonWeaponProcs.TryGet(highProc, out var highKind) && highKind.Kind == lowKind
                          orderby matchingKind descending
                          select (low, high, lowProc, highProc)).First();
            var results = new Dictionary<(int Tier, int Rank, int Level), (int Armor, int Preview, int Hit)>();
            try
            {
                caster.Invulnerable = true;
                target.Invulnerable = false;
                target.MyStats.CurrentHP = target.MyStats.CurrentMaxHP = 1000000;
                enemy.enabled = false;
                for (int angle = 0; angle < 360; angle += 30)
                {
                    var near = target.transform.position + Quaternion.Euler(0, angle, 0) * Vector3.forward * 3f;
                    if (!NavMesh.SamplePosition(near, out var stand, 2f, NavMesh.AllAreas)) continue;
                    caster.transform.position = stand.position + .15f * Vector3.up;
                    Physics.SyncTransforms();
                    if (Visible(target) && Near(caster, target, 5f)) break;
                }
                foreach (var entry in slots) (entry.Slot.MyItem, entry.Slot.Quantity) = (inventory.Empty, 1);
                inventory.UpdatePlayerInventory();
                int baseline = (int)nativeBuffStat.GetValue(player);
                log($"SAMPLES {worn.low.WornEffect.SpellName} from {worn.low.ItemName} and {worn.high.ItemName}.");
                log($"SAMPLES {weapon.lowProc.SpellName} and {weapon.highProc.SpellName}, real target {enemy.NPCName}.");
                game.spellExperienceScrollPending = true;
                foreach (int tier in new[] { 1, 2 })
                foreach (int rank in new[] { 0, 10 })
                foreach (int level in new[] { 0, 50 })
                {
                    var armor = tier == 1 ? worn.low : worn.high;
                    var item = tier == 1 ? weapon.low : weapon.high;
                    var proc = tier == 1 ? weapon.lowProc : weapon.highProc;
                    var book = new SpellMasteryBook(Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                        "gear-effect-test-" + Guid.NewGuid().ToString("N")));
                    game.currentMastery = book;
                    if (level > 0)
                    {
                        book.AwardPrecise(MasteryKey(armor.WornEffect), int.MaxValue);
                        book.AwardPrecise(MasteryKey(proc), int.MaxValue);
                    }
                    int quality = EquipmentFusion.StandardQuality(rank);
                    var armorSlot = slots.First(entry => slotKind(entry.Slot) == armor.RequiredSlot).Slot;
                    if (worn.low.RequiredSlot != worn.high.RequiredSlot)
                    {
                        var other = slots.First(entry => slotKind(entry.Slot) == (tier == 1 ? worn.high : worn.low).RequiredSlot).Slot;
                        (other.MyItem, other.Quantity) = (inventory.Empty, 1);
                    }
                    (armorSlot.MyItem, armorSlot.Quantity) = (armor, quality);
                    (inventory.MH.MyItem, inventory.MH.Quantity) = (inventory.Empty, 1);
                    inventory.UpdatePlayerInventory();
                    var buff = DungeonWornEffects.Effective(armor.WornEffect, rank, player);
                    int applied = (int)nativeBuffStat.GetValue(player) - baseline;
                    Check(applied == worn.field.Read(buff) && player.StatusEffects.Any(status => status?.Effect == buff),
                        $"T{tier} +{rank} mastery {level} applied {applied} worn {worn.field.Name}, expected {worn.field.Read(buff)}.");
                    (inventory.MH.MyItem, inventory.MH.Quantity) = (item, quality);
                    inventory.UpdatePlayerInventory();
                    Check(game.MasteryLevel(MasteryKey(proc)) == level && game.MasteryLevel(MasteryKey(buff)) == level,
                        "The test did not load the requested mastery levels.");
                    var landed = new List<int>();
                    var rng = UnityEngine.Random.state;
                    try
                    {
                        UnityEngine.Random.InitState(57108);
                        for (int sample = 0; sample < 40; sample++)
                        {
                            target.MyStats.CurrentHP = target.MyStats.CurrentMaxHP;
                            Fire(proc);
                            int dealt = target.MyStats.CurrentMaxHP - target.MyStats.CurrentHP;
                            if (dealt > 0) landed.Add(dealt);
                            yield return null;
                        }
                    }
                    finally { UnityEngine.Random.state = rng; }
                    int preview = ItemProcDamageAgainst(proc, player, target, rank);
                    Check(landed.Count >= 12 && preview > 0, "Too few damage procs landed to measure the typical hit.");
                    landed.Sort();
                    int live = landed[landed.Count / 2];
                    int minimum = landed[0];
                    bool canCrit = CanCritNativeBlast(proc, player);
                    int heroicRolls = HeroicCombatCaps.ItemProcBonusRolls(caster);
                    int criticalLow = ItemProcDamageAgainst(proc, player, target, rank,
                        canCrit ? RebirthBonuses.CriticalMultiplier(1.1f, player) : 1f, canCrit ? 0 : Math.Min(1, heroicRolls));
                    int criticalHigh = ItemProcDamageAgainst(proc, player, target, rank,
                        canCrit ? RebirthBonuses.CriticalMultiplier(1.3f, player) : 1f, heroicRolls);
                    Check(minimum == preview && landed.All(hit => hit == preview || hit >= criticalLow && hit <= criticalHigh),
                        $"T{tier} +{rank} mastery {level}: target forecast {preview} (crit {criticalLow}–{criticalHigh}), "
                        + $"actual {minimum}–{landed.Last()}, base {CurrentItemProcDamage(proc, player, rank)}, "
                        + $"penetration {NativeDirectPenetration(proc, player, itemProc: true):0.##}, Arcane Might "
                        + $"{HeroicCombatCaps.ArcaneMightMultiplier(caster):0.##}, {heroicRolls} Heroic rolls, target {target.MyStats.MyName}.");
                    bool TooltipContains(Item shown, string text)
                    {
                        close.Invoke(window, null);
                        window.DisplayItem(shown, new Vector2(Screen.width * .4f, Screen.height * .6f), quality, inventory);
                        Canvas.ForceUpdateCanvases();
                        return panel.GetComponentsInChildren<TMP_Text>().Any(label => label.text.Contains(text)
                            && label.text.Contains($"Mastery {level}/50"));
                    }
                    GameData.PlayerControl.CurrentTarget = target;
                    string targetLine = $"{preview:N0} {proc.MyDamageType.ToString().ToLowerInvariant()} damage vs {target.MyStats.MyName}";
                    Check(TooltipContains(armor, buff.SpellDesc) && TooltipContains(item, targetLine),
                        "The worn bonus or proc preview was missing from the item tooltip.");
                    AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "LoadSpellDetails", new[] { typeof(Spell), typeof(bool) })
                        .Invoke(window, new object[] { proc, false });
                    var detail = (TMP_Text)AccessTools.Field(typeof(ItemInfoWindow), "SpellDetailsDesc").GetValue(window);
                    Check(detail.text.Contains(targetLine), "The detailed proc tooltip did not show the same target damage.");
                    AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "CloseSpellDetailsWindow").Invoke(window, null);
                    GameData.PlayerControl.CurrentTarget = null;
                    Check(TooltipContains(item, $"{CurrentItemProcDamage(proc, player, rank):N0} {proc.MyDamageType.ToString().ToLowerInvariant()} damage before target modifiers"),
                        "The item tooltip did not show untargeted damage with no target selected.");
                    results[(tier, rank, level)] = (applied, preview, live);
                    log($"PASS T{tier} +{rank} mastery {level} · worn {worn.field.Name} +{applied} · target preview and noncritical damage {preview} · median {live} · crit range {criticalLow}–{criticalHigh} ({landed.Count}/40 landed).");
                }
                foreach (var entry in results)
                {
                    var (tier, rank, level) = entry.Key;
                    var next = new[] { (tier + 1, rank, level), (tier, rank + 10, level), (tier, rank, level + 50) };
                    foreach (var key in next)
                        if (results.TryGetValue(key, out var value))
                            Check(value.Armor > entry.Value.Armor && value.Preview > entry.Value.Preview && value.Hit > entry.Value.Hit,
                                $"A measured effect did not increase from {entry.Key} to {key}.");
                }

                game.spellExperienceScrollPending = false;
                game.currentMastery = new SpellMasteryBook(Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                    "gear-effect-xp-test-" + Guid.NewGuid().ToString("N")));
                game.masteryCreditWindows.Clear();
                inventory.UpdatePlayerInventory();
                var wornKey = MasteryKey(worn.high.WornEffect);
                var procKey = MasteryKey(weapon.highProc);
                int savedPlayerHp = player.CurrentHP;
                try
                {
                    caster.Invulnerable = false;
                    player.CurrentHP = player.CurrentMaxHP;
                    caster.DamageMe(Math.Max(1, Math.Min(120, player.CurrentMaxHP / 4)), true,
                        GameData.DamageType.Physical, target, false, false, 0);
                }
                finally
                {
                    player.CurrentHP = savedPlayerHp;
                    caster.Invulnerable = true;
                }
                var progress = game.currentMastery.Progress(procKey);
                for (int i = 0; i < 10 && game.currentMastery.Progress(procKey) == progress; i++)
                {
                    target.MyStats.CurrentHP = target.MyStats.CurrentMaxHP;
                    Fire(weapon.highProc);
                    yield return null;
                }
                Check(wornKey != procKey && game.currentMastery.Progress(wornKey) != SpellMasteryBook.ProgressAt(0)
                    && game.currentMastery.Progress(procKey) != progress, "Worn and proc mastery did not earn independent XP.");
                log("PASS An incoming enemy hit and a landed item proc awarded XP to independent mastery tracks.");

                var native = GameData.ItemDB.ItemDB.First(item => item && item.WornEffect
                    && item.WornEffect.AC > 0 && !DungeonLoot.IsDungeonGear(item));
                var nativeWorn = native.WornEffect;
                DungeonWornEffects.Register(nativeWorn);
                var nativeKey = MasteryKey(nativeWorn);
                Check(nativeKey != null && nativeKey != wornKey, "Native worn mastery reused a dungeon effect track.");
                var normal = DungeonWornEffects.Effective(nativeWorn, 0, player);
                game.currentMastery.AwardPrecise(nativeKey, int.MaxValue);
                var trained = DungeonWornEffects.Effective(nativeWorn, 10, player);
                Check(trained.AC > normal.AC && nativeWorn.AC == normal.AC, "A native worn effect did not gain armor without changing the original spell.");
                string lore = DungeonTooltipLore(native, EquipmentFusion.StandardQuality(10));
                Check(lore.Contains($"+{trained.AC} AC") && lore.Contains("Mastery 50/50"),
                    "The native item preview did not show the current worn stats and mastery XP.");
                log($"PASS Native worn effect {nativeWorn.SpellName} previewed +{trained.AC} AC at fusion +10 and mastery 50, up from +{normal.AC} AC.");
            }
            finally
            {
                close.Invoke(window, null);
                game.currentMastery = original;
                game.spellExperienceScrollPending = originalPending;
                foreach (var entry in slots) (entry.Slot.MyItem, entry.Slot.Quantity) = (entry.MyItem, entry.Quantity);
                inventory.UpdatePlayerInventory();
                caster.Invulnerable = originalInvulnerability;
                target.Invulnerable = targetInvulnerability;
                target.MyStats.CurrentMaxHP = targetMax;
                target.MyStats.CurrentHP = targetHP;
                enemy.enabled = enemyEnabled;
            }
        }
    }
}
#endif
