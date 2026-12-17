#if KRAKENGARD_FIXTURE
using System.IO;
using HarmonyLib;
using UnityEngine.AI;
#endif
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static string CombatSpellRecordKey(Spell spell) => DungeonLoot.IsProc(spell) ? SpellKey(spell) : MasteryKey(spell);

        private static IEnumerable<Spell> ItemProcSpells(Item item)
        {
            if (item == null) yield break;
            if (item.WeaponProcOnHit != null && item.WeaponProcChance > 0) yield return item.WeaponProcOnHit;
            if (item.IsWand && item.WandEffect != null && item.WandProcChance > 0) yield return item.WandEffect;
            if (item.IsBow && item.BowEffect != null && item.BowProcChance > 0) yield return item.BowEffect;
        }

        private static IEnumerable<Spell> EquippedProcMasterySpells(Stats player) =>
            player?.MyInv?.EquipmentSlots?.Where(slot => slot != null)
                .SelectMany(slot => ItemProcSpells(slot.MyItem)
                    .Concat(new[] { slot.MyItem?.WornEffect, slot.MyItem?.ItemEffectOnClick }.Where(spell => spell != null)))
                ?? Enumerable.Empty<Spell>();

        private static int ItemProcDamage(Spell spell, float power, Stats caster, int equipmentRank = -1, float critical = 1f,
            int heroicBonusRolls = 0) =>
            Mathf.RoundToInt(ScaleNativeSpellDamage(NativeDamageBeforeAtlas(spell, caster, critical, includeSpellFocus: false,
                itemProc: true, heroicBonusRolls: heroicBonusRolls),
                MasteryBonus(power, healing: false, periodic: false), CastingRank(spell, caster),
                caster, spell, periodic: false, equipmentRank: equipmentRank));

        internal static int CurrentItemProcDamage(Spell spell, Stats caster, int equipmentRank = -1) =>
            ItemProcDamageAgainst(spell, caster, null, equipmentRank);

        private static int ItemProcDamageAgainst(Spell spell, Stats caster, Character target, int equipmentRank, float critical = 1f,
            int heroicBonusRolls = 0)
        {
            int amount = ItemProcDamage(spell, active?.MasteryPower(MasteryKey(spell)) ?? 0f, caster,
                equipmentRank < 0 ? EquippedEffectRank(spell, caster) : equipmentRank, critical, heroicBonusRolls);
            amount = Scale(amount, RebirthBonuses.DamagePercent(caster));
            if (caster?.Myself != null && active is FusionGameplay game)
            {
                if (game.HasBoon(caster.Myself, Boon.Lucid)) amount = Scale(amount, LucidDamageBonus);
                amount = game.DreamBondDamage(caster.Myself, target, amount);
                amount += game.ThunderCrownBonus(spell, target, amount);
                amount += game.PreviewExposure(target, caster, amount);
            }
            if (caster?.Myself == null) return amount;
            amount = HeroicCombatCaps.PreviewHeroicSpellHit(amount, caster.Myself);
            return PreviewMagicHit(amount, target, spell.MyDamageType, NativeDirectPenetration(spell, caster, itemProc: true),
                DamageCeiling(spell.TargetDamage * 15, caster.Myself), caster.Level);
        }

        internal static int CurrentItemProcHealing(Spell spell, Stats caster, int equipmentRank = -1)
        {
            int amount = DungeonLoot.IsProc(spell) ? spell.TargetHealing : NativeHealBeforeAtlas(spell, caster);
            amount = DungeonItemSpells.TryGet(spell, out var itemEffect)
                ? DungeonItemSpells.Amount(spell, amount, itemEffect.Tier, caster, equipmentRank)
                : ScaleItemSpellAmount(spell, caster, amount, equipmentRank);
            return SpellHealingValue(amount, active?.MasteryPower(MasteryKey(spell)) ?? 0f,
                CastingRank(spell, caster), caster, false, spell);
        }

        private static string EquipmentUseValues(Spell spell, Stats caster, int equipmentRank)
        {
            if (DungeonItemSpells.TryGet(spell, out var itemEffect))
            {
                if (itemEffect.Kind == DungeonItemSpells.Effect.MinorHealing)
                    return $"{CurrentItemProcHealing(spell, caster, equipmentRank):N0} healing before criticals";
                if (itemEffect.Kind == DungeonItemSpells.Effect.MinorRegeneration)
                {
                    int tick = NativeHealingTicks(spell).FirstOrDefault();
                    if (tick > 0)
                    {
                        int rank = CastingRank(spell, caster);
                        int basis = tick + NativeHealingTickWisdom(caster) + NativeRankHealingPerTick(spell, rank);
                        int amount = DungeonItemSpells.Amount(spell, basis, itemEffect.Tier, caster, equipmentRank);
                        return $"{SpellHealingValue(amount, active?.MasteryPower(MasteryKey(spell)) ?? 0f, rank, caster, true, spell):N0} healing per tick before criticals";
                    }
                }
                return DungeonItemSpells.Describe(spell, caster, equipmentRank);
            }
            string native = string.Join(" · ", NativeSpellValues(spell, CastingRank(spell, caster), caster, equipmentRank: equipmentRank));
            return native.Length > 0 ? native : spell.SpellDesc;
        }

        private static IEnumerable<string> ItemProcValues(Spell proc, Stats caster, int equipmentRank = -1)
        {
            float power = active?.MasteryPower(MasteryKey(proc)) ?? 0f;
            int rank = CastingRank(proc, caster);
            var target = DamagePreviewTarget(caster);
            if (proc.TargetDamage > 0 && proc.Type != Spell.SpellType.StatusEffect)
            {
                int damage = CurrentItemProcDamage(proc, caster, equipmentRank);
                string school = proc.MyDamageType.ToString().ToLowerInvariant();
                if (target == null)
                    yield return $"{damage:N0} {school} damage before target modifiers";
                else
                {
                    int hit = ItemProcDamageAgainst(proc, caster, target, equipmentRank);
                    yield return $"{hit:N0} {school} damage vs {target.MyStats.MyName}";
                    bool canCrit = CanCritNativeBlast(proc, caster);
                    int heroicRolls = proc.Type == Spell.SpellType.Damage ? HeroicCombatCaps.ItemProcBonusRolls(caster.Myself) : 0;
                    if (canCrit || heroicRolls > 0)
                    {
                        int low = ItemProcDamageAgainst(proc, caster, target, equipmentRank,
                            canCrit ? RebirthBonuses.CriticalMultiplier(1.1f, caster) : 1f, canCrit ? 0 : 1);
                        int high = ItemProcDamageAgainst(proc, caster, target, equipmentRank,
                            canCrit ? RebirthBonuses.CriticalMultiplier(1.3f, caster) : 1f, heroicRolls);
                        if (high > hit) yield return low == high ? $"Critical hit {high:N0}" : $"Critical hit {low:N0}–{high:N0}";
                    }
                }
            }
            if (NativeDirectHealing(proc) > 0 || DungeonWeaponProcs.TryGet(proc, out var support)
                && support.Kind == DungeonWeaponProcs.Effect.Mending)
            {
                yield return $"{CurrentItemProcHealing(proc, caster, equipmentRank):N0} healing before criticals";
            }
            if (!DungeonLoot.IsProc(proc))
            {
                foreach (string value in NativeSpellValues(proc, rank, caster, equipmentRank: Math.Max(0, equipmentRank))
                    .Where(value => !value.StartsWith("Damage:", StringComparison.Ordinal)
                        && (!value.StartsWith("Healing ", StringComparison.Ordinal)
                            || value.EndsWith(" per tick", StringComparison.Ordinal))))
                    yield return value;
            }
            if (proc.Type == Spell.SpellType.StatusEffect || AttachedEffect(proc) != null)
            {
                var effect = AttachedEffect(proc) ?? proc;
                if (effect.TargetDamage > 0 && effect.SpellDurationInTicks > 0)
                {
                    int snapshot = NativeDamageBeforeAtlas(proc, caster, includeSpellFocus: false);
                    if (IsNativeAreaDamage(proc)) snapshot -= Mathf.Max(0, proc.TargetDamage);
                    int Tick(float amount) => Scale(Mathf.RoundToInt(ScaleNativeSpellDamage(amount,
                        MasteryBonus(power, healing: false, periodic: true), rank, caster, proc, periodic: true,
                        effect.MyDamageType, effect, equipmentRank: equipmentRank)), RebirthBonuses.DamagePercent(caster));
                    int tickBase = effect.TargetDamage + snapshot;
                    yield return target == null ? $"{Tick(tickBase):N0} damage per tick before target modifiers"
                        : $"{PreviewNativeTick(effect, tickBase, target, Tick)} damage per tick vs {target.MyStats.MyName}";
                }
            }
            if (DungeonWeaponProcs.TryGet(proc, out var procEffect) && procEffect.Kind is not DungeonWeaponProcs.Effect.Strike
                and not DungeonWeaponProcs.Effect.Venom and not DungeonWeaponProcs.Effect.Burn and not DungeonWeaponProcs.Effect.Mending)
            {
                int gearRank = equipmentRank < 0 ? EquippedEffectRank(proc, caster) : equipmentRank;
                if (procEffect.Kind is DungeonWeaponProcs.Effect.Rally or DungeonWeaponProcs.Effect.Protection)
                {
                    foreach (string value in NativeBuffValues(proc, proc, caster, rank, gearRank)) yield return value;
                    yield return $"{proc.SpellDurationInTicks} ticks before duration bonuses";
                }
                else yield return DungeonWeaponProcs.EffectDescription(proc, procEffect.Kind, procEffect.Tier,
                    ItemEffectProgress(proc, caster, gearRank));
            }
        }

        private static void ShowItemProcDetails(ItemInfoWindow __instance, Spell __0, Item ___CurrentlyDisplaying, TMP_Text ___SpellDetailsDesc)
        {
            var player = GameData.PlayerStats;
            if (player == null || ___SpellDetailsDesc == null || __0 == null || ___CurrentlyDisplaying == null) return;
            bool worn = ___CurrentlyDisplaying.WornEffect == __0;
            bool use = ___CurrentlyDisplaying.ItemEffectOnClick == __0;
            bool proc = ItemProcSpells(___CurrentlyDisplaying).Contains(__0);
            if (!worn && !use && !proc) return;
            int quality = tooltipEquipmentQuality.TryGetValue(__instance, out var shown) ? shown.Value : 1;
            int rank = Math.Max(0, EquipmentFusion.RankOf(quality));
            if (worn)
            {
                DungeonWornEffects.Register(__0);
                if (DungeonWornEffects.MasteryKey(__0) == null) return;
            }
            var effects = worn ? DungeonWornEffects.Values(DungeonWornEffects.Effective(__0, rank, player))
                : use ? new[] { EquipmentUseValues(__0, player, rank) } : ItemProcValues(__0, player, rank);
            var lines = effects.Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
            if (lines.Length == 0) lines = new[] { __0.SpellDesc ?? "" };
            string heading = worn ? "While equipped" : use ? "On-use spell" : "On-hit spell";
            ___SpellDetailsDesc.text = string.Join("\n", new[] { $"<color=#FFD389>{heading}</color>" }.Concat(lines)
                .Concat(new[] { "", EquipmentMasteryProgress(__0, player) }));
        }

#if KRAKENGARD_FIXTURE
        internal static IEnumerable<object> VerifyItemProcMastery(Stats player, NPC[] enemies, Action<string> log)
        {
            var game = active ?? throw new InvalidOperationException("Spell mastery is unavailable.");
            if (game.GetLedger(player) == null) throw new InvalidOperationException("Isolated character ledger is unavailable.");
            var caster = player.Myself;
            caster.Invulnerable = true;
            var target = enemies.Where(npc => npc && npc.NPCName == "Molorai Militia Warrior")
                .Select(npc => npc.GetComponent<Character>()).First(enemy => enemy && enemy.Alive && enemy.isActiveAndEnabled);
            for (int angle = 0; angle < 360; angle += 45)
            {
                var close = target.transform.position + Quaternion.Euler(0, angle, 0) * Vector3.forward * 3f;
                if (!NavMesh.SamplePosition(close, out var stand, 2f, NavMesh.AllAreas)) continue;
                caster.transform.position = stand.position + .15f * Vector3.up;
                Physics.SyncTransforms();
                if (Visible(target) && Near(caster, target, 5f)) break;
            }
            var original = game.currentMastery;
            string path = Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                "proc-masteries-test-" + Guid.NewGuid().ToString("N"));
            var book = new SpellMasteryBook(path);
            var savedHealth = (target.MyStats.CurrentMaxHP, target.MyStats.CurrentHP, target.Invulnerable, player.CurrentHP);
            var window = GameData.ItemInfoWindow;
            var closeItem = AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "CloseItemWindow");
            var closeDetails = AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "CloseSpellDetailsWindow");
            var start = AccessTools.DeclaredMethod(typeof(CastSpell), "StartSpellFromProc",
                new[] { typeof(Spell), typeof(Stats), typeof(float), typeof(bool), typeof(float) });
            var resolve = AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell");
            var assigned = AccessTools.Field(typeof(SpellVessel), "spell");
            void Check(bool success, string message)
            {
                if (!success) throw new InvalidOperationException(message);
                log("PASS " + message);
            }
            void ResolveProc(Spell spell)
            {
                var vessel = UnityEngine.Object.FindObjectsOfType<SpellVessel>()
                    .First(effect => ReferenceEquals(assigned.GetValue(effect), spell));
                try { resolve.Invoke(vessel, null); }
                finally { UnityEngine.Object.Destroy(vessel.gameObject); }
            }
            void Fire(Spell spell, Stats recipient)
            {
                GameData.PlayerControl.CurrentTarget = recipient.Myself;
                if (!(bool)start.Invoke(caster.MySpells, new object[] { spell, recipient, 1f, false, 1f }))
                    throw new InvalidOperationException("Native proc would not start: " + spell.SpellName);
                ResolveProc(spell);
            }
            try
            {
                game.currentMastery = book;
                game.masteryCreditWindows.Clear();
                target.MyStats.CurrentHP = target.MyStats.CurrentMaxHP = 100000;
                var bloodbane = DungeonLoot.DropBonepits(0, 1, 0);
                var proc = ItemProcSpells(bloodbane).Single();
                var higher = ItemProcSpells(DungeonLoot.DropBonepits(0, 10, 0)).Single();
                var bolt = SpellConstellations.Catalog().First(spell => spell.SpellName == "Magic Bolt");
                string boltKey = MasteryKey(bolt);
                string key = MasteryKey(proc);
                var native = GameData.ItemDB.ItemDB.Where(item => item && !DungeonLoot.IsDungeonGear(item))
                    .SelectMany(item => ItemProcSpells(item).Where(ability => ability.TargetDamage > 0)
                        .Select(ability => (Item: item, Spell: ability))).ToArray();
                foreach (var sample in native.Where(pair => pair.Item.ItemLevel <= 15).OrderBy(pair => pair.Item.ItemLevel).Take(24))
                    log($"VANILLA {sample.Item.ItemName} Lv{sample.Item.ItemLevel} · {sample.Spell.SpellName} · {sample.Spell.TargetDamage} base");
                Check(proc.TargetDamage >= 25 && higher.TargetDamage > proc.TargetDamage
                    && SpellMasteryBook.ValidId(key) && MasteryKey(higher) == key && key != boltKey,
                    $"Bloodbane Brand Strike uses one independent track across item tiers ({proc.TargetDamage} base at Tier 1, {higher.TargetDamage} at Tier 10).");

                int baseline = ItemProcDamage(proc, 0, player);
                book.AwardPrecise(boltKey, book.ExperienceToNextLevel(boltKey, 9));
                Check(game.MasteryLevel(boltKey) == 10 && game.MasteryLevel(key) == 0
                    && ItemProcDamage(proc, game.MasteryPower(key), player) == baseline,
                    "Magic Bolt mastery 10 leaves Bloodbane damage and XP unchanged.");
                var previousBolt = book.Progress(boltKey);
                var before = book.Progress(key);
                target.Invulnerable = true;
                Fire(proc, target.MyStats);
                yield return null;
                Check(book.Progress(key) == before, "An immune target grants no proc mastery XP.");
                target.Invulnerable = false;
                int hit = 0;
                for (int i = 0; i < 10 && hit == 0; i++)
                {
                    target.MyStats.CurrentHP = target.MyStats.CurrentMaxHP;
                    Fire(proc, target.MyStats);
                    hit = target.MyStats.CurrentMaxHP - target.MyStats.CurrentHP;
                    yield return null;
                }
                Check(hit > 0 && book.Progress(key) != before && book.Progress(boltKey) == previousBolt,
                    $"A Bloodbane proc landed for {hit} and awarded XP to Bloodbane alone.");
                Check(game.Meter.Rows(false).Any(row => row.Name == proc.SpellName && row.Total >= hit),
                    "Bloodbane has its own combat-meter row.");
                before = book.Progress(key);
                Fire(higher, target.MyStats);
                Check(book.Progress(key) == before, "Variants of Bloodbane use the same XP credit window.");
                book.AwardPrecise(key, book.ExperienceToNextLevel(key, 9));
                int improved = ItemProcDamage(proc, game.MasteryPower(key), player);
                int skilled = 0;
                for (int i = 0; i < 12; i++)
                {
                    target.MyStats.CurrentHP = target.MyStats.CurrentMaxHP;
                    Fire(proc, target.MyStats);
                    skilled = Math.Max(skilled, target.MyStats.CurrentMaxHP - target.MyStats.CurrentHP);
                    yield return null;
                }
                Check(game.MasteryLevel(key) == 10 && improved > baseline && skilled > hit,
                    $"Bloodbane mastery 10 raised its pre-resistance damage {baseline} → {improved}; sampled live hits {hit} → {skilled}.");
                var vanillaBolt = native.First(entry => SpellKey(entry.Spell) == boltKey);
                log($"VANILLA {vanillaBolt.Item.ItemName} Magic Bolt proc · {vanillaBolt.Spell.TargetDamage} base · current damage estimate {CurrentItemProcDamage(vanillaBolt.Spell, player)}");
                game.masteryCreditWindows.Clear();
                before = book.Progress(boltKey);
                var beforeBloodbane = book.Progress(key);
                for (int i = 0; i < 10 && book.Progress(boltKey) == before; i++)
                {
                    Fire(vanillaBolt.Spell, target.MyStats);
                    yield return null;
                }
                Check(book.Progress(boltKey) != before && book.Progress(key) == beforeBloodbane,
                    "A native item casting actual Magic Bolt still awards XP to Magic Bolt alone.");

                var checkProc = AccessTools.DeclaredMethod(typeof(Stats), "CheckProc", new[] { typeof(Item), typeof(Character) });
                float listedChance = bloodbane.WeaponProcChance;
                game.masteryCreditWindows.Clear();
                var beforeOnHit = book.Progress(key);
                try
                {
                    bloodbane.WeaponProcChance = 100f;
                    for (int i = 0; i < 10 && book.Progress(key) == beforeOnHit; i++)
                    {
                        checkProc.Invoke(player, new object[] { bloodbane, target });
                        ResolveProc(proc);
                        yield return null;
                    }
                }
                finally { bloodbane.WeaponProcChance = listedChance; }
                Check(book.Progress(key) != beforeOnHit, $"The game's real weapon proc roll awarded Bloodbane mastery XP (listed chance {listedChance}%).");

                var bracer = DungeonLoot.Drop(1, 6, 0);
                var healingProc = ItemProcSpells(bracer).Single(spell => spell.TargetHealing > 0);
                string healingKey = MasteryKey(healingProc);
                var minorHealing = SpellConstellations.Catalog().First(spell => spell.SpellName == "Minor Healing");
                string minorKey = MasteryKey(minorHealing);
                var previousMinor = book.Progress(minorKey);
                Check(healingKey != key && healingKey != minorKey, "The bracer's named healing proc has its own mastery track.");
                before = book.Progress(healingKey);
                player.CurrentHP = player.CurrentMaxHP;
                Fire(healingProc, player);
                Check(book.Progress(healingKey) == before, "Overhealing from an item proc grants no mastery XP.");
                player.CurrentHP = player.CurrentMaxHP / 2;
                int beforeHeal = player.CurrentHP;
                Fire(healingProc, player);
                Check(player.CurrentHP > beforeHeal && book.Progress(healingKey) != before && book.Progress(minorKey) == previousMinor,
                    $"A healing proc restored {player.CurrentHP - beforeHeal} HP and trained {healingProc.SpellName} alone.");
                closeItem.Invoke(window, null);
                window.DisplayItem(bloodbane, new Vector2(Screen.width * .4f, Screen.height * .6f), 1, player.MyInv);
                AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "LoadSpellDetails", new[] { typeof(Spell), typeof(bool) })
                    .Invoke(window, new object[] { proc, false });
                var text = (TMP_Text)AccessTools.Field(typeof(ItemInfoWindow), "SpellDetailsDesc").GetValue(window);
                Check(text.text.Contains($"{CurrentItemProcDamage(proc, player):N0} void damage")
                    && text.text.Contains($"{proc.SpellName} mastery") && text.text.Contains($"Level {game.MasteryLevel(key)}"),
                    "The right-click proc details show its current damage and independent mastery XP.");
                var testWeapons = Enumerable.Range(1, 10)
                    .SelectMany(tier => new[] { DungeonLoot.Drop(0, tier, 0), DungeonLoot.DropTomb(0, tier, 0),
                        DungeonLoot.DropBonepits(0, tier, 0) })
                    .SelectMany(ItemProcSpells).ToArray();
                Spell Find(DungeonWeaponProcs.Effect kind) =>
                    testWeapons.First(spell => DungeonWeaponProcs.TryGet(spell, out var effect) && effect.Kind == kind);
                Check(testWeapons.Length >= 25
                    && testWeapons.Select(spell => DungeonWeaponProcs.TryGet(spell, out var effect) ? effect.Kind : (DungeonWeaponProcs.Effect?)null)
                        .Distinct().Count() >= 10,
                    $"{testWeapons.Length} sampled attack weapons across all three dungeons span at least ten real proc mechanics.");
                var wardProc = Find(DungeonWeaponProcs.Effect.Ward);
                var siphon = Find(DungeonWeaponProcs.Effect.Siphon);
                var sunder = Find(DungeonWeaponProcs.Effect.Sunder);
                var venom = Find(DungeonWeaponProcs.Effect.Venom);
                var protection = Find(DungeonWeaponProcs.Effect.Protection);
                void TriggerUntil(Spell effect, Stats recipient, Func<bool> applied)
                {
                    for (int attempt = 0; attempt < 16 && !applied(); attempt++) Fire(effect, recipient);
                    Check(applied(), $"{effect.SpellName} applied its combat effect through the native proc resolver.");
                }
                game.barriers.Remove(caster);
                TriggerUntil(wardProc, target.MyStats, () =>
                    game.barriers.TryGetValue(caster, out var shield) && shield.SpellName == wardProc.SpellName);
                game.barriers.Remove(caster);
                player.CurrentMana = 0;
                TriggerUntil(siphon, target.MyStats, () => player.CurrentMana > 0);
                TriggerUntil(sunder, target.MyStats, () => game.ArmorCrackPercent(target.MyStats) > 0);
                TriggerUntil(venom, target.MyStats, () =>
                    target.MyStats.StatusEffects.Any(status => status?.Effect == venom.StatusEffectToApply && status.Duration > 0));
                Check(GameData.SpellDatabase.GetSpellByID(venom.StatusEffectToApply.Id) == venom.StatusEffectToApply,
                    "The poison proc’s periodic effect resolves by its saved ID.");
                TriggerUntil(protection, target.MyStats, () =>
                    player.StatusEffects.Any(status => status?.Effect == protection && status.Duration > 0));
                var testEquipment = Enumerable.Range(1, 10).SelectMany(tier => Enumerable.Range(0, 7)
                    .SelectMany(family => Enumerable.Range(0, 6).Select(entry => DungeonLoot.Drop(family, tier, entry))))
                    .Where(item => item.Classes.Contains(player.CharacterClass)).ToArray();
                var clickable = testEquipment.First(item => item.ItemEffectOnClick != null
                        && DungeonItemSpells.TryGet(item.ItemEffectOnClick, out var effect) && effect.Kind == DungeonItemSpells.Effect.Shell);
                var slotKind = AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType");
                var equipped = player.MyInv.EquipmentSlots.First(slot => slotKind(slot) == clickable.RequiredSlot);
                var savedItem = equipped.MyItem;
                int savedQuantity = equipped.Quantity;
                var use = AccessTools.DeclaredMethod(typeof(ItemIcon), "UseConsumable");
                try
                {
                    equipped.MyItem = clickable;
                    equipped.Quantity = 1;
                    game.barriers.Remove(caster);
                    use.Invoke(equipped, null);
                    Check(game.barriers.TryGetValue(caster, out var itemWard) && itemWard.SpellName == clickable.ItemEffectOnClick.SpellName
                        && equipped.MyItem == clickable && equipped.Quantity == 1, "The equipped Ancient Shell echo wards the Druid without consuming the item.");
                    game.barriers.Remove(caster);
                    use.Invoke(equipped, null);
                    Check(!game.barriers.ContainsKey(caster), "The shared item recharge blocks a second immediate activation.");
                }
                finally
                {
                    equipped.MyItem = savedItem;
                    equipped.Quantity = savedQuantity;
                    game.barriers.Remove(caster);
                }
                foreach (DungeonGearBonuses.Kind kind in Enum.GetValues(typeof(DungeonGearBonuses.Kind)))
                {
                    var accessory = testEquipment.First(item => DungeonGearBonuses.Has(item, kind));
                    var slot = player.MyInv.EquipmentSlots.First(candidate => slotKind(candidate) == accessory.RequiredSlot);
                    var previousItem = slot.MyItem;
                    try
                    {
                        slot.MyItem = player.MyInv.Empty;
                        float Measure() => kind switch
                        {
                            DungeonGearBonuses.Kind.ProcChance => DungeonGearBonuses.AdjustProcChance(10, player),
                            DungeonGearBonuses.Kind.CriticalChance => RebirthBonuses.SpellCriticalChance(player),
                            _ => RebirthBonuses.CriticalMultiplier(1.3f, player)
                        };
                        float beforeGear = Measure();
                        float meleeBefore = WorldrootGameplay.MeleeCriticalBonus(player);
                        slot.MyItem = accessory;
                        float equippedValue = Measure();
                        Check(equippedValue > beforeGear && (kind != DungeonGearBonuses.Kind.CriticalChance
                            || WorldrootGameplay.MeleeCriticalBonus(player) > meleeBefore),
                            $"{accessory.ItemName} moves {kind} from {beforeGear:0.##} to {equippedValue:0.##}.");
                        slot.MyItem = player.MyInv.Empty;
                        Check(Measure() == beforeGear, $"{kind} returns to baseline after unequipping.");
                    }
                    finally
                    {
                        slot.MyItem = previousItem;
                    }
                }
                book.Flush();
                var reloaded = new SpellMasteryBook(path);
                Check(reloaded.Progress(key) == book.Progress(key) && reloaded.Progress(key).Level == 10
                    && reloaded.Progress(healingKey) == book.Progress(healingKey)
                    && reloaded.Progress(boltKey) == book.Progress(boltKey),
                    "The independent proc and vanilla mastery records survive a reload.");
                reloaded.AwardPrecise(key, reloaded.ExperienceToNextLevel(key, 49));
                Check(reloaded.RebirthSkill(key, useScroll: false), "Bloodbane can rebirth independently at mastery 50.");
                var reborn = new SpellMasteryBook(path);
                Check(reborn.Progress(key).Level == 1 && reborn.BankedPower(key) > 0
                    && reborn.Progress(healingKey) == book.Progress(healingKey)
                    && reborn.Progress(boltKey) == book.Progress(boltKey),
                    "Bloodbane keeps its banked bonus after reload and its rebirth leaves the other spells alone.");
            }
            finally
            {
                closeDetails.Invoke(window, null);
                closeItem.Invoke(window, null);
                (target.MyStats.CurrentMaxHP, target.MyStats.CurrentHP, target.Invulnerable, player.CurrentHP) = savedHealth;
                game.currentMastery = original;
                game.masteryCreditWindows.Clear();
            }
        }
#endif
    }
}
