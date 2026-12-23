#if PALADIN_FIXTURE
using System;
using System.IO;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using Affixes = AscendantRealms.EquipmentEnchantments;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private void VerifySpellCriticalAffixes(Stats player, Character enemy)
        {
            var inventory = player.MyInv;
            var originalGear = inventory.EquipmentSlots.Select(slot => (slot, slot.MyItem, slot.Quantity)).ToArray();
            var field = AccessTools.Field(typeof(WorldrootGameplay), "store");
            var originalAtlas = field.GetValue(worldroot);
            var originalRandom = UnityEngine.Random.state;
            string scratch = PaladinFixtureOutput + ".spell-crit-atlas";
            try
            {
                var atlas = new GrandAtlas();
                atlas.SetBudget(GrandAtlas.Cap);
                var changed = new[] { (1, 5), (3, 5), (8, 4) };
                foreach (var node in changed)
                    RequirePaladinTest(atlas.BuyPath(node.Item1, node.Item2) && AtlasPassives.For(node.Item1, node.Item2).Single().Amount == 2,
                        GrandAtlas.Specs[node.Item1] + " offers one +2% spell-critical node");
                RequirePaladinTest(atlas.RawPassive(AtlasStat.SpellCriticalChance) == 6, "The three Atlas nodes stack to six points");
                File.WriteAllText(scratch, "AscendantRealms atlas v4\nxp:" + GrandAtlas.MaxAtlasXp + "\n"
                    + string.Concat(atlas.OrderedAllocations.Select(node => $"{node.Branch}:{node.Node}\n")));
                field.SetValue(worldroot, new AtlasStore(scratch));
                foreach (var slot in inventory.EquipmentSlots.Where(slot => Affixes.IsEnchanted(slot.MyItem))) slot.MyItem = inventory.Empty;
                inventory.UpdatePlayerInventory();
                var bolt = SpellConstellations.CatalogForClass(player.CharacterClass).First(spell => spell.SpellName == "Magic Bolt");
                var poison = SpellConstellations.CatalogForClass(player.CharacterClass).First(spell => spell.SpellName == "Weak Poison");
                var effect = new StatusEffect(poison, true, true, player.Myself);
                var native = GameData.ItemDB.ItemDB.Where(item => item != null && Affixes.Eligible(item)).ToArray();
                ItemIcon Equip(Item.SlotType slotType, Item original, Affixes.Kind? kind = null)
                {
                    var slot = inventory.EquipmentSlots.First(candidate => EquipmentSlotType(candidate) == slotType);
                    slot.MyItem = kind == null ? original : GameData.ItemDB.GetItemByID(Affixes.VariantId(original.Id, kind.Value, 10));
                    slot.Quantity = 1;
                    inventory.UpdatePlayerInventory();
                    RequirePaladinTest(slot.MyItem != null && (kind == null || Affixes.Decode(slot.MyItem.Id, out _, out var actual, out int tier)
                        && actual == kind && tier == 10), $"{original.ItemName} resolves with {kind?.ToString() ?? "its original item data"}");
                    return slot;
                }

                int CountCriticals(bool periodic)
                {
                    UnityEngine.Random.InitState(712);
                    return Enumerable.Range(0, 10000).Count(_ => RollKeystoneDamageCritical(player.Myself, periodic) > 1f);
                }

                var head = native.First(item => item.RequiredSlot == Item.SlotType.Head && Affixes.Options(item).Contains(Affixes.Kind.SpellPrecision));
                Equip(Item.SlotType.Head, head);
                float atlasChance = WorldrootGameplay.SpellCriticalChance(player);
                int baseDirect = CountCriticals(false), baseTick = CountCriticals(true);
                Equip(Item.SlotType.Head, head, Affixes.Kind.SpellPrecision);
                int newDirect = CountCriticals(false), newTick = CountCriticals(true);
                RequirePaladinTest(atlasChance == 6 && WorldrootGameplay.SpellCriticalChance(player) == 11
                    && newDirect > baseDirect && (newTick > baseTick || Mathf.Clamp(player.Myself.MySkills.GetAscensionRank(CriticalDotsAscensionId), 0, 3) == 3),
                    $"Spell Precision adds 5 points to the Atlas’s 6; critical rolls out of 10,000 direct {baseDirect} → {newDirect}, ticks {baseTick} → {newTick}");

                var back = native.First(item => item.RequiredSlot == Item.SlotType.Back && Affixes.Options(item).Contains(Affixes.Kind.Withering));
                Equip(Item.SlotType.Back, back);
                float direct = WorldrootGameplay.StackedSpellDamage(player, bolt.Id, false);
                float periodic = WorldrootGameplay.StackedSpellDamage(player, bolt.Id, true);
                float lowerTick = ApplyPeriodicDamage(effect, player, 1000, false, enemy.MyStats);
                Equip(Item.SlotType.Back, back, Affixes.Kind.Withering);
                float upperTick = ApplyPeriodicDamage(effect, player, 1000, false, enemy.MyStats);
                float directChange = WorldrootGameplay.StackedSpellDamage(player, bolt.Id, false) - direct;
                float tickChange = WorldrootGameplay.StackedSpellDamage(player, bolt.Id, true) - periodic;
                RequirePaladinTest(Math.Abs(directChange) < .001f && Math.Abs(tickChange - 15) < .001f && upperTick > lowerTick,
                    $"Withering changes direct scaling by {directChange:0.##}%, tick scaling by {tickChange:0.##}%, and tick damage from {lowerTick:0} to {upperTick:0}");

                var bow = native.First(item => item.ThisWeaponType == Item.WeaponType.TwoHandBow && Affixes.Options(item).Contains(Affixes.Kind.Vicious));
                Equip(Item.SlotType.Primary, bow);
                float spellCrit = RebirthBonuses.CriticalMultiplier(1.2f, player), dotCrit = RebirthBonuses.CriticalMultiplier(1.5f, player);
                int BowCrit()
                {
                    UnityEngine.Random.InitState(613);
                    enemy.MyStats.CurrentHP = enemy.MyStats.CurrentMaxHP;
                    DealArrowDamage(enemy, 5000, true, GameData.DamageType.Physical, player.Myself, false, true, 0);
                    return enemy.MyStats.CurrentMaxHP - enemy.MyStats.CurrentHP;
                }
                int bowCrit = BowCrit();
                Equip(Item.SlotType.Primary, bow, Affixes.Kind.Vicious);
                int enchantedBowCrit = BowCrit();
                RequirePaladinTest(enchantedBowCrit > bowCrit && RebirthBonuses.CriticalMultiplier(1f, player) == 1f
                    && Math.Abs(RebirthBonuses.CriticalMultiplier(1.2f, player) / spellCrit - 1.08f) < .001f
                    && Math.Abs(RebirthBonuses.CriticalMultiplier(1.5f, player) / dotCrit - 1.08f) < .001f,
                    $"Vicious adds its listed 8% once to critical spell hits and ticks; live bow crit {bowCrit} → {enchantedBowCrit}");
            }
            finally
            {
                UnityEngine.Random.state = originalRandom;
                field.SetValue(worldroot, originalAtlas);
                foreach (var (slot, item, quality) in originalGear) (slot.MyItem, slot.Quantity) = (item, quality);
                inventory.UpdatePlayerInventory();
                File.Delete(scratch);
            }
        }

        private void VerifyEnchantmentStats(Stats player, Character enemy, GrandAtlas atlas)
        {
            var inventory = player.MyInv;
            var saved = inventory.EquipmentSlots.Select(slot => (Slot: slot, Item: slot.MyItem, Quality: slot.Quantity)).ToArray();
            var native = GameData.ItemDB.ItemDB.Where(item => item != null && Affixes.Eligible(item)).ToArray();
            var skullcap = native.First(item => item.RequiredSlot == Item.SlotType.Head
                && item.ItemName.IndexOf("Shivering", StringComparison.OrdinalIgnoreCase) >= 0);
            var head = inventory.EquipmentSlots.First(slot => EquipmentSlotType(slot) == Item.SlotType.Head);
            var bolt = EnchantableSpells().First(spell => spell.SpellName == "Magic Bolt");
            string[] attributeNames = { "Str", "End", "Dex", "Agi", "Int", "Wis", "Cha" };
            const int attributeBranch = 10;
            RequirePaladinTest(atlas.RestoreNode(attributeBranch, 0), "Prepared an Atlas build with existing Dexterity and Agility");
            foreach (int node in Enumerable.Range(1, GrandAtlas.NodeCount - 1)
                .Where(node => AtlasPassives.For(attributeBranch, node).Any(reward => reward.Stat is AtlasStat.Dexterity or AtlasStat.Agility)))
                atlas.RestoreNode(attributeBranch, node);
            int rawDex = atlas.RawPassive(AtlasStat.Dexterity);
            int rawAgi = atlas.RawPassive(AtlasStat.Agility);
            RequirePaladinTest(rawDex > 20 && rawAgi > 20,
                $"Atlas Dexterity {rawDex} and Agility {rawAgi} exceed the diminishing-returns threshold");

            void Equip(ItemIcon slot, Item item, int quality = 1)
            {
                slot.MyItem = item;
                slot.Quantity = quality;
                inventory.UpdatePlayerInventory();
            }

            Item Variant(Item item, Affixes.Kind kind, int tier, Affixes.Primary primary = Affixes.Primary.None, string spellId = null)
            {
                string id = Affixes.AffixId(item.Id, kind, tier, primary, spellId);
                var result = GameData.ItemDB.GetItemByID(id);
                if (result == null || result.Id != id) throw new InvalidOperationException($"Could not resolve {item.ItemName} with {kind} {tier}");
                return result;
            }

            void CheckPrimary(int index, int quality)
            {
                var primary = (Affixes.Primary)(index + 1);
                var getter = AccessTools.Method(typeof(Stats), "GetCurrent" + attributeNames[index]);
                var display = (TMP_Text)AccessTools.Field(typeof(CalcStats), "Disp" + attributeNames[index]).GetValue(GameData.PlayerStatDisp);
                var stat = AccessTools.Field(typeof(Item), attributeNames[index]);
                var enchanted = Variant(skullcap, Affixes.Kind.Spellward, 4, primary);
                Equip(head, skullcap, quality);
                int before = (int)getter.Invoke(player, null);
                int dexterityBefore = player.GetCurrentDex();
                Equip(head, enchanted, quality);
                int after = (int)getter.Invoke(player, null);
                int expected = enchanted.CalcStat((int)stat.GetValue(enchanted), quality) - skullcap.CalcStat((int)stat.GetValue(skullcap), quality);
                RequirePaladinTest(after - before == expected && display.text == after.ToString()
                    && Affixes.DescribeItemPrimary(enchanted, quality, primary, 4).Contains($"(+{expected})"),
                    $"{skullcap.ItemName} {primary}, item quality {quality}: {before} → {after}, sheet shows +{expected}");
                if (primary == Affixes.Primary.Agility)
                    RequirePaladinTest(player.GetCurrentDex() == dexterityBefore,
                        $"The Agility enchant leaves Dexterity at {dexterityBefore}");
                Equip(head, skullcap, quality);
                RequirePaladinTest((int)getter.Invoke(player, null) == before && display.text == before.ToString(),
                    $"Removing the {primary} enchant restores the same-frame character sheet value");
            }

            try
            {
                for (int i = 0; i < attributeNames.Length; i++) CheckPrimary(i, 1);
                CheckPrimary(2, EquipmentFusion.StandardQuality(10));
                CheckPrimary(3, EquipmentFusion.StandardQuality(10));
                var agilityGear = native.Where(piece => piece.RequiredSlot != Item.SlotType.Head && piece.Agi > 0
                    && piece.WornEffect == null && inventory.EquipmentSlots.Any(slot => EquipmentSlotType(slot) == piece.RequiredSlot))
                    .OrderByDescending(piece => piece.Agi).First();
                var agilitySlot = inventory.EquipmentSlots.First(slot => EquipmentSlotType(slot) == agilityGear.RequiredSlot);
                var agilityKind = Affixes.Options(agilityGear).First();
                var enchantedCap = Variant(skullcap, Affixes.Kind.Spellward, 4, Affixes.Primary.Agility);
                var enchantedGear = Variant(agilityGear, agilityKind, 4, Affixes.Primary.Agility);
                foreach (int quality in new[] { 1, EquipmentFusion.StandardQuality(10) })
                {
                    Equip(head, inventory.Empty);
                    Equip(agilitySlot, inventory.Empty);
                    int bare = player.GetCurrentAgi();
                    Equip(head, skullcap, quality);
                    Equip(agilitySlot, agilityGear, quality);
                    int geared = player.GetCurrentAgi();
                    int baseGear = skullcap.CalcStat(skullcap.Agi, quality) + agilityGear.CalcStat(agilityGear.Agi, quality);
                    Equip(head, enchantedCap, quality);
                    int oneEnchant = player.GetCurrentAgi();
                    int capBonus = enchantedCap.CalcStat(enchantedCap.Agi, quality) - skullcap.CalcStat(skullcap.Agi, quality);
                    Equip(agilitySlot, enchantedGear, quality);
                    int twoEnchants = player.GetCurrentAgi();
                    int gearBonus = enchantedGear.CalcStat(enchantedGear.Agi, quality) - agilityGear.CalcStat(agilityGear.Agi, quality);
                    var displayed = (TMP_Text)AccessTools.Field(typeof(CalcStats), "DispAgi").GetValue(GameData.PlayerStatDisp);
                    RequirePaladinTest(baseGear > 0 && geared == bare + baseGear && oneEnchant == geared + capBonus
                        && twoEnchants == oneEnchant + gearBonus && displayed.text == twoEnchants.ToString(),
                        $"Agility stacks with native {agilityGear.ItemName} at quality {quality}: {bare} + {baseGear} gear + {capBonus} skullcap + {gearBonus} second enchant = {twoEnchants}");
                }
                Equip(head, skullcap);
                Equip(agilitySlot, agilityGear);
                atlas.Reset();

                foreach (var group in saved.Where(entry => EquipmentSlotType(entry.Slot) != 0)
                    .GroupBy(entry => EquipmentSlotType(entry.Slot)))
                {
                    var slot = group.First().Slot;
                    var item = native.FirstOrDefault(piece => piece.RequiredSlot == group.Key
                        || group.Key == Item.SlotType.Primary && piece.RequiredSlot == Item.SlotType.PrimaryOrSecondary);
                    if (item == null) continue;
                    Equip(slot, item);
                    int before = player.GetCurrentDex();
                    var enchanted = Variant(item, Affixes.Options(item).First(), 10, Affixes.Primary.Dexterity);
                    Equip(slot, enchanted);
                    RequirePaladinTest(player.GetCurrentDex() - before == 60,
                        $"{group.Key} applies the full +60 Dexterity at enchantment Tier X");
                    Equip(slot, item);
                }

                foreach (Affixes.Kind kind in Enum.GetValues(typeof(Affixes.Kind)))
                {
                    var item = native.First(piece => inventory.EquipmentSlots.Any(slot => EquipmentSlotType(slot) == piece.RequiredSlot)
                        && Affixes.Options(piece).Contains(kind));
                    var slot = inventory.EquipmentSlots.First(candidate => EquipmentSlotType(candidate) == item.RequiredSlot);
                    Equip(slot, item);
                    float before = Affixes.RawBonus(player, kind);
                    float effectiveBefore = EnchantmentFixtureValue(kind, player, bolt);
                    for (int tier = 1; tier <= Affixes.MaxTier; tier++)
                    {
                        var enchanted = Variant(item, kind, tier);
                        Equip(slot, enchanted);
                        float delta = Affixes.RawBonus(player, kind) - before;
                        if (Math.Abs(delta - Affixes.Percent(kind, tier) * Affixes.Hands(item)) >= .001f
                            || string.IsNullOrEmpty(Affixes.DescribeItemSecondary(enchanted, 1, kind, tier)))
                            throw new InvalidOperationException($"{kind} tier {tier} did not equip or display correctly.");
                    }
                    float effectiveAfter = EnchantmentFixtureValue(kind, player, bolt);
                    RequirePaladinTest(float.IsNaN(effectiveBefore) || effectiveAfter > effectiveBefore,
                        $"{kind} equipped and displayed at all ten ranks"
                        + (float.IsNaN(effectiveBefore) ? "" : $" · live value {effectiveBefore:0.##} → {effectiveAfter:0.##}"));
                    Equip(slot, item);
                    RequirePaladinTest(Math.Abs(Affixes.RawBonus(player, kind) - before) < .001f,
                        $"{kind} stopped contributing immediately after removal");
                }

                Equip(head, skullcap);
                float plainDamage = WorldrootGameplay.StackedSpellDamage(player, bolt.Id, false);
                float plainTicks = WorldrootGameplay.StackedSpellDamage(player, bolt.Id, true);
                Equip(head, Variant(skullcap, Affixes.Kind.Spellward, 4, spellId: bolt.Id));
                RequirePaladinTest(Math.Abs(WorldrootGameplay.StackedSpellDamage(player, bolt.Id, false) - plainDamage - 12) < .001f
                    && Math.Abs(WorldrootGameplay.StackedSpellDamage(player, bolt.Id, true) - plainTicks - 12) < .001f
                    && Math.Abs(Affixes.SpellDamage(player, "unrelated_spell")) < .001f,
                    "Tertiary affix adds its listed 12% only to the matching spell and its damage ticks");

                var bow = native.First(item => item.ThisWeaponType == Item.WeaponType.TwoHandBow && item.RequiredSlot is Item.SlotType.Primary or Item.SlotType.PrimaryOrSecondary);
                var weaponSlot = inventory.EquipmentSlots.First(slot => EquipmentSlotType(slot) == Item.SlotType.Primary);
                int ArrowHit(bool critical)
                {
                    enemy.MyStats.CurrentHP = enemy.MyStats.CurrentMaxHP;
                    int hp = enemy.MyStats.CurrentHP;
                    DealArrowDamage(enemy, 5000, true, GameData.DamageType.Physical, player.Myself, false, critical, 0);
                    return hp - enemy.MyStats.CurrentHP;
                }
                Equip(weaponSlot, bow);
                var rolls = UnityEngine.Random.state;
                int baseline = ArrowHit(true);
                Equip(weaponSlot, Variant(bow, Affixes.Kind.Vicious, 10));
                UnityEngine.Random.state = rolls;
                int vicious = ArrowHit(true);
                Equip(weaponSlot, Variant(bow, Affixes.Kind.Forceful, 10));
                UnityEngine.Random.state = rolls;
                int forceful = ArrowHit(true);
                RequirePaladinTest(baseline > 0 && vicious > baseline && forceful > baseline,
                    $"Real bow impacts: plain {baseline}, Vicious {vicious}, Forceful {forceful}");

                Equip(weaponSlot, bow);
                UnityEngine.Random.state = rolls;
                int normalRoll = player.CalcBowDamage(50, 0, enemy.MyStats, 100);
                Equip(weaponSlot, Variant(bow, Affixes.Kind.Striking, 10));
                UnityEngine.Random.state = rolls;
                int strikingRoll = player.CalcBowDamage(50, 0, enemy.MyStats, 100);
                RequirePaladinTest(normalRoll > 0 && strikingRoll == normalRoll + 10,
                    $"Striking added 10 flat bow damage to the same roll ({normalRoll} → {strikingRoll})");

                Equip(weaponSlot, Variant(bow, Affixes.Kind.Siphoning, 10));
                player.CurrentMana = 100;
                ArrowHit(false);
                RequirePaladinTest(player.CurrentMana > 100, $"A damaging bow hit restored {player.CurrentMana - 100} mana with Siphoning");

                Equip(weaponSlot, Variant(bow, Affixes.Kind.Vampiric, 10));
                player.CurrentHP = 100;
                ArrowHit(false);
                RequirePaladinTest(player.CurrentHP > 100, $"A damaging bow hit restored {player.CurrentHP - 100} health with Vampiric");

                Equip(weaponSlot, Variant(bow, Affixes.Kind.Hamstring, 10));
                var slowTarget = UnityEngine.Object.FindObjectsOfType<NPC>().Select(npc => npc.GetComponent<Character>())
                    .First(target => target != null && target.IsAliveForFixture(player.Myself) && target.BossXp < 1f && !target.MyStats.Rooted);
                gearSlows.Remove(slowTarget.MyStats);
                TriggerWeaponEnchants(player, slowTarget, 100);
                RequirePaladinTest(gearSlows.TryGetValue(slowTarget.MyStats, out var appliedSlow)
                    && Math.Abs(appliedSlow.End - Time.time - 3f) < .02f
                    && ScaleCombatMovementSpeed(slowTarget.MyStats, 100) < 100,
                    "Hamstring applied its three-second movement slow to a susceptible enemy");

                var ringSlot = inventory.EquipmentSlots.First(slot => EquipmentSlotType(slot) == Item.SlotType.Ring);
                var ring = native.First(item => item.RequiredSlot == Item.SlotType.Ring);
                Equip(weaponSlot, bow);
                Equip(ringSlot, Variant(ring, Affixes.Kind.Restoring, 10));
                player.CurrentHP = 100;
                TriggerWeaponEnchants(player, slowTarget, 100);
                RequirePaladinTest(player.CurrentHP > 100, $"Restoring restored {player.CurrentHP - 100} health on a melee hit");

                var armorSlot = inventory.EquipmentSlots.First(slot => EquipmentSlotType(slot) == Item.SlotType.Chest);
                var armor = native.First(item => item.RequiredSlot == Item.SlotType.Chest
                    && Affixes.Options(item).Contains(Affixes.Kind.Guardian) && Affixes.Options(item).Contains(Affixes.Kind.Steadfast));
                Equip(armorSlot, armor);
                int plainIncoming = 1000;
                ApplyIncomingHit(player.Myself, ref plainIncoming, enemy, out _, physical: false);
                Equip(armorSlot, Variant(armor, Affixes.Kind.Guardian, 10));
                int guardedIncoming = 1000;
                ApplyIncomingHit(player.Myself, ref guardedIncoming, enemy, out _, physical: false);
                RequirePaladinTest(guardedIncoming < plainIncoming,
                    $"Guardian reduced an incoming attack from {plainIncoming} to {guardedIncoming} before native mitigation");

                var stunSpell = ScriptableObject.CreateInstance<Spell>();
                stunSpell.StunTarget = true;
                Equip(armorSlot, Variant(armor, Affixes.Kind.Steadfast, 10));
                int resisted = 0;
                UnityEngine.Random.InitState(732);
                for (int i = 0; i < 128; i++)
                {
                    EnterStunAttempt(player, stunSpell, out var prior);
                    if (ResistCurrentStun(false, player, stunSpell))
                    {
                        var status = new StatusEffect(stunSpell, true, true, enemy);
                        RecordStunEffect(status, stunSpell, player);
                        if (IsEffectiveStun(status)) throw new InvalidOperationException("A resisted stun was still effective.");
                        resisted++;
                    }
                    LeaveStunAttempt(prior);
                }
                UnityEngine.Object.Destroy(stunSpell);
                RequirePaladinTest(resisted > 0 && resisted < 128, $"Steadfast prevented the stun on {resisted} of 128 seeded attempts");
                UnityEngine.Random.state = rolls;
            }
            finally
            {
                foreach (var entry in saved) { entry.Slot.MyItem = entry.Item; entry.Slot.Quantity = entry.Quality; }
                inventory.UpdatePlayerInventory();
            }
        }

        private static float EnchantmentFixtureValue(Affixes.Kind kind, Stats player, Spell spell)
        {
            switch (kind)
            {
                case Affixes.Kind.Fortified:
                case Affixes.Kind.Vitality: return player.CurrentMaxHP;
                case Affixes.Kind.Mindful:
                case Affixes.Kind.Reservoir: return player.GetCurrentMaxMana();
                case Affixes.Kind.Plated: return player.GetCurrentAC();
                case Affixes.Kind.Resonant: return player.GetCurrentRes();
                case Affixes.Kind.Assault: return player.AtkRollModifier;
                case Affixes.Kind.Quickstrike: return NativeHaste(player);
                case Affixes.Kind.Spellward: return player.GetCurrentMR();
                case Affixes.Kind.Elementward: return player.GetCurrentER();
                case Affixes.Kind.Antivenom: return player.GetCurrentPR();
                case Affixes.Kind.Voidward: return player.GetCurrentVR();
                case Affixes.Kind.Spiritual:
                    return float.Parse(((TMP_Text)AccessTools.Field(typeof(CalcStats), "DispManaRegen")
                        .GetValue(GameData.PlayerStatDisp)).text);
                case Affixes.Kind.Arcane: return WorldrootGameplay.StackedSpellDamage(player, spell.Id, false);
                case Affixes.Kind.Rejuvenating: return WorldrootGameplay.ScaleSpellHealing(100, 0, player, 0);
                case Affixes.Kind.Swiftcast: return -EffectiveKeystoneCastTime(8, 18, 0, player);
                case Affixes.Kind.Beastmaster: return WorldrootGameplay.CombinedBonus(player, AtlasStat.CompanionDamage, kind);
                case Affixes.Kind.Precise: return HealingCriticals.Chances(player.Myself, false).Critical;
                case Affixes.Kind.Fleet: return (float)AccessTools.Field(typeof(Stats), "actualRunSpeed").GetValue(player);
                case Affixes.Kind.Farcast: return EnchantRange(100, player);
                case Affixes.Kind.Spellwoven: return WorldrootGameplay.StrengthenBuff(100, player);
                case Affixes.Kind.Lingering: return WorldrootGameplay.ExtendBuff(10, player);
                case Affixes.Kind.Forceful: return WorldrootGameplay.PhysicalDamagePercent(player);
                default: return float.NaN;
            }
        }
    }
}
#endif
