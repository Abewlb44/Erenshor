#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private void VerifyRestoredRegenerationAndScrolls(Stats player)
        {
            var inventory = GameData.PlayerInv;
            var spell = RestoredMinorRegeneration();
            var worn = GameData.SpellDatabase.GetSpellByID("11784192");
            var scroll = GameData.ItemDB.GetItemByID(MinorRegenerationScrollId);
            RequirePaladinTest(worn.WornEffect && !spell.WornEffect && GameData.SpellDatabase.GetSpellByID(spell.Id) == spell
                && SpellConstellations.CatalogForClass(player.CharacterClass).Contains(spell),
                "Castable Minor Regeneration resolved by its own ID while the worn effect stayed separate");
            var previous = inventory.StoredSlots.Select(slot => (Slot: slot, slot.MyItem, slot.Quantity)).ToArray();
            var known = player.Myself.MySpells.KnownSpells;
            var original = currentMastery;
            string scratch = PaladinFixtureOutput + ".restore-regen-xp";
            int hp = player.CurrentHP;
            StatusEffect status = null;
            try
            {
                RequirePaladinTest(ClaimMinorRegeneration(player) && !CanClaimMinorRegeneration(player),
                    "Claim added the scroll once to the Druid’s Spells bag");
                RequirePaladinTest(inventory.AddItemToInv(scroll, 2), "Picked up two identical regeneration scrolls");
                var regenStack = inventory.StoredSlots.Single(slot => slot.MyItem == scroll);
                RequirePaladinTest(regenStack.Quantity == 3, "The three regeneration scrolls occupied one slot");
                AccessTools.DeclaredMethod(typeof(ItemIcon), "GamepadConsumeOrLoot").Invoke(regenStack, null);
                RequirePaladinTest(known.Contains(spell) && regenStack.Quantity == 2,
                    "Learning used exactly one scroll and kept two fusion copies");

                var native = NativeSpellScrolls().First(item => item.TeachSpell.SpellName == "Magic Bolt");
                int before = inventory.StoredSlots.Where(slot => slot.MyItem == native).Sum(ScrollQuantity);
                RequirePaladinTest(inventory.AddItemToInv(native, 2) && inventory.AddItemToInv(native, 1) && native.Stackable
                    && inventory.StoredSlots.Where(slot => slot.MyItem == native).Sum(ScrollQuantity) == before + 3,
                    "Native spell scroll pickups were stackable and fusion counted all three copies");

                currentMastery = new SpellMasteryBook(scratch);
                player.CurrentHP = player.CurrentMaxHP / 2;
                var owner = player.Myself;
                var vessel = UnityEngine.Object.Instantiate(GameData.EffectDB.ParticleFXVessel).GetComponent<SpellVessel>();
                vessel.CreateSpellChargeEffect(spell, player.transform, player, owner.MySpells, 60f, false, false, 1f);
                try { AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell").Invoke(vessel, null); }
                finally { UnityEngine.Object.Destroy(vessel.gameObject); }
                status = player.StatusEffects.FirstOrDefault(effect => effect?.Effect == spell && effect.Duration > 0);
                int startingHp = player.CurrentHP;
                int xpBefore = currentMastery.ExperienceToNextLevel(MasteryKey(spell), 49);
                player.TickEffects(false);
                RequirePaladinTest(status != null && player.CurrentHP > startingHp
                    && currentMastery.ExperienceToNextLevel(MasteryKey(spell), 49) < xpBefore,
                    $"The restored spell healed {player.CurrentHP - startingHp} HP on a native tick and awarded spell mastery XP");
            }
            finally
            {
                known.Remove(spell);
                if (status != null) status.Duration = 0;
                foreach (var (slot, item, amount) in previous)
                {
                    slot.MyItem = item;
                    slot.Quantity = amount;
                    slot.UpdateSlotImage();
                }
                player.CurrentHP = hp;
                currentMastery = original;
                masteryCreditWindows.Clear();
                File.Delete(scratch);
                File.Delete(scratch + ".lock");
            }
        }

        private void VerifyMinorRegeneration(Stats player)
        {
            var worn = GameData.SpellDatabase.GetSpellByID("11784192");
            var related = GameData.SpellDatabase.SpellDatabase.Where(entry => entry != null &&
                (entry.SpellName == "Minor Regeneration" || entry.StatusEffectToApply == worn)).ToArray();
            RequirePaladinTest(worn != null && worn.WornEffect && related.All(entry => entry.WornEffect),
                "Minor Regeneration is a worn effect with no castable counterpart in the native spell database");
            var items = GameData.ItemDB.ItemDB.Where(item => item != null && item.WornEffect == worn).ToArray();
            PaladinLog("ITEM SOURCES " + string.Join(", ", items.Select(item => item.ItemName)));
            var tunic = items.First(item => item.ItemName == "Fungus Covered Tunic");
            var inventory = player.MyInv;
            var slot = inventory.EquipmentSlots.First(entry => EquipmentSlotType(entry) == tunic.RequiredSlot);
            var (original, quality) = (slot.MyItem, slot.Quantity);
            int previousHp = player.CurrentHP;
            string key = MasteryKey(worn);
            int xpBefore = currentMastery.ExperienceToNextLevel(key, 49);
            try
            {
                slot.MyItem = tunic;
                slot.Quantity = 1;
                inventory.UpdatePlayerInventory();
                player.CalcStats();
                RequirePaladinTest(player.StatusEffects.Any(effect => effect?.Effect == worn && effect.Duration > 0),
                    "Equipping Fungus Covered Tunic applied Minor Regeneration");
                player.CurrentHP = player.CurrentMaxHP / 2;
                int before = player.CurrentHP;
                int sheetRegen = player.GetCurrentHPRegen();
                player.TickEffects(false);
                RequirePaladinTest(player.CurrentHP - before == worn.TargetHealing,
                    $"The equipped effect restored {player.CurrentHP - before} HP per tick while the sheet regen stat read {sheetRegen}");
                RequirePaladinTest(currentMastery.ExperienceToNextLevel(key, 49) == xpBefore,
                    "The worn effect did not award spell mastery XP");
                slot.MyItem = inventory.Empty;
                slot.Quantity = 1;
                inventory.UpdatePlayerInventory();
                player.CalcStats();
                for (int tick = 0; tick < worn.SpellDurationInTicks + 1; tick++) player.TickEffects(true);
                RequirePaladinTest(!player.StatusEffects.Any(effect => effect?.Effect == worn && effect.Duration > 0),
                    "Unequipping the tunic stopped refreshing the effect and it expired");
            }
            finally
            {
                slot.MyItem = original;
                slot.Quantity = quality;
                inventory.UpdatePlayerInventory();
                player.CalcStats();
                player.CurrentHP = Math.Min(previousHp, player.CurrentMaxHP);
            }
        }

        private static (float Multiplier, int Healed)? observedNativeRegen;
        private static int beforeNativeRegen;

        private static void MeasureNativeRegenStart(Stats __instance)
        {
            if (__instance == GameData.PlayerStats) beforeNativeRegen = __instance.CurrentHP;
        }

        private static void MeasureNativeRegenEnd(Stats __instance, float __0)
        {
            if (__instance == GameData.PlayerStats) observedNativeRegen = (__0, __instance.CurrentHP - beforeNativeRegen);
        }

        private void VerifyNativeRanksAndHealthRegen(Stats player)
        {
            var harmony = new Harmony("ascendant.fixture.health-regeneration");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "RegenEffects", new[] { typeof(float) }),
                prefix: PatchMethod(nameof(MeasureNativeRegenStart)), postfix: PatchMethod(nameof(MeasureNativeRegenEnd)));
            var update = AccessTools.DeclaredMethod(typeof(Stats), "Update");
            var tickTime = AccessTools.Field(typeof(Stats), "TickTime");
            var control = GameData.PlayerControl;
            int priorHP = player.CurrentHP, priorMana = player.CurrentMana;
            float recentDamage = player.RecentDmg, recentCast = player.RecentCast;
            bool sitting = control.Sitting, inCombat = GameData.InCombat;
            object priorTickTime = tickTime.GetValue(player);
            try
            {
                foreach (var (label, attacked, cast) in new[] { ("recent hit", true, false), ("recent cast", false, true), ("rested", false, false) })
                {
                    player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 10);
                    player.RecentDmg = attacked ? 300f : 0f;
                    player.RecentCast = cast ? 300f : 0f;
                    control.Sitting = false;
                    GameData.InCombat = attacked;
                    tickTime.SetValue(player, -1f);
                    observedNativeRegen = null;
                    float displayed = WorldrootGameplay.HealthRegenerationPerTick(player);
                    update.Invoke(player, null);
                    float expectedMultiplier = (attacked || cast ? 1f : 50f) * HeroicCombatCaps.RegenerationMultiplier(player.Myself);
                    RequirePaladinTest(observedNativeRegen is { } result && Math.Abs(result.Multiplier - expectedMultiplier) < .001f
                        && Math.Abs(result.Healed - Math.Min(displayed, player.CurrentMaxHP * .9f)) <= 2f,
                        $"HP regen {label}: sheet {displayed:0.#}/tick, native multiplier {observedNativeRegen?.Multiplier}, recovered {observedNativeRegen?.Healed}");
                }
            }
            finally
            {
                harmony.UnpatchSelf();
                control.Sitting = sitting;
                GameData.InCombat = inCombat;
                player.RecentDmg = recentDamage;
                player.RecentCast = recentCast;
                tickTime.SetValue(player, priorTickTime);
                player.CurrentHP = priorHP;
                player.CurrentMana = priorMana;
            }

            var spell = RestoredMinorRegeneration();
            var scrollKeys = NativeSpellScrolls().Where(scroll => !scroll.TeachSpell.WornEffect)
                .Select(scroll => SpellKey(scroll.TeachSpell)).ToHashSet(StringComparer.Ordinal);
            var catalog = SpellConstellations.Catalog().Where(entry => entry.UsedBy?.Count > 0).ToArray();
            var druid = SpellConstellations.CatalogForClass(player.CharacterClass);
            RequirePaladinTest(spell != null && druid.Contains(spell) && scrollKeys.Contains(SpellKey(spell)),
                "Castable Minor Regeneration is included in the Druid tier finder and has a stackable scroll source");
            PaladinLog($"SPELL CATALOG | {catalog.Length} class-usable entries | {druid.Length} Druid entries | {catalog.Count(entry => scrollKeys.Contains(SpellKey(entry)))} with scrolls");
            foreach (var entry in LearnedSpells().Where(entry => !scrollKeys.Contains(SpellKey(entry))))
                PaladinLog($"LEARNED WITHOUT NATIVE SCROLL | {entry.SpellName} | {entry.Id} | L{entry.RequiredLevel}");
            int auditedRanks = 0;
            foreach (var entry in catalog.Where(entry => scrollKeys.Contains(SpellKey(entry))))
            {
                var route = SpellConstellations.For(entry);
                if (!GrandAtlas.IsSecondary(route.Node)) throw new InvalidOperationException("No secondary tier node for " + entry.SpellName);
                for (int rank = 0; rank <= FusionLedger.MaxRank; rank++)
                {
                    if (SpellTierSections(entry, rank).Length < 2)
                        throw new InvalidOperationException($"Missing rank preview for {entry.SpellName} +{rank}.");
                    auditedRanks++;
                }
            }
            RequirePaladinTest(auditedRanks == catalog.Count(entry => scrollKeys.Contains(SpellKey(entry))) * 11,
                $"Audited {auditedRanks} Base–+10 previews across all scroll-backed player spells");
            var known = player.Myself.MySpells.KnownSpells;
            var example = druid.FirstOrDefault(entry => CanHaveNativeFusionScroll(entry)
                && !scrollKeys.Contains(SpellKey(entry)) && !known.Contains(entry));
            if (example != null)
            {
                RequirePaladinTest(!LearnedSpellsWithoutScrolls().Any(item => item.TeachSpell == example),
                    $"A fallback copy cannot put the unlearned {example.SpellName} into the universal pool");
                known.Add(example);
                try
                {
                    var replacement = LearnedSpellsWithoutScrolls().Single(item => item.TeachSpell == example);
                    RequirePaladinTest(replacement.Stackable && GameData.ItemDB.GetItemByID(replacement.Id) == replacement,
                        $"A learned spell with no native scroll gained a persistent stackable fusion copy ({example.SpellName})");
                }
                finally { known.Remove(example); }
            }
            var oldLedger = ledger;
            var oldMastery = currentMastery;
            string scratch = PaladinFixtureOutput + ".regen-ranks";
            var savedRandom = UnityEngine.Random.state;
            var originalStatus = player.StatusEffects.ToArray();
            var durations = originalStatus.Select(effect => effect?.Duration ?? 0f).ToArray();
            bool teachForTrial = !known.Contains(spell);
            bool invulnerable = player.Myself.Invulnerable;
            try
            {
                player.Myself.Invulnerable = false;
                if (teachForTrial) known.Add(spell);
                ledger = new FusionLedger(scratch);
                currentMastery = new SpellMasteryBook(scratch + ".xp");
                string key = SpellKey(spell);
                RequirePaladinTest(ledger.AddCopies(key, FusionLedger.MaxCopies), "Prepared Minor Regeneration fusion copies");
                var regenVessel = AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell");
                int last = 0;
                for (int rank = 0; rank <= FusionLedger.MaxRank; rank++)
                {
                    if (rank > 0) RequirePaladinTest(ledger.Upgrade(key) && SpellRank(spell) == rank, $"Fused Minor Regeneration to +{rank}");
                    Array.Copy(originalStatus, player.StatusEffects, originalStatus.Length);
                    for (int i = 0; i < originalStatus.Length; i++)
                        if (originalStatus[i]?.Effect == spell)
                            player.StatusEffects[i] = new StatusEffect(null, false, false, null);
                    player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 10);
                    player.CurrentMana = player.GetCurrentMaxMana();
                    UnityEngine.Random.InitState(41);
                    var vessel = UnityEngine.Object.Instantiate(GameData.EffectDB.ParticleFXVessel).GetComponent<SpellVessel>();
                    vessel.CreateSpellChargeEffect(spell, player.transform, player, player.Myself.MySpells, 60f, false, false, 1f);
                    try { regenVessel.Invoke(vessel, null); }
                    finally { UnityEngine.Object.Destroy(vessel.gameObject); }
                    var regeneration = player.StatusEffects.FirstOrDefault(effect => effect?.Effect == spell && effect.Duration > 0);
                    RequirePaladinTest(regeneration != null, $"Minor Regeneration +{rank} applied a native healing status");
                    int before = player.CurrentHP;
                    player.TickEffects(false);
                    int healed = player.CurrentHP - before;
                    RequirePaladinTest(healed > last, $"Minor Regeneration +{rank} healed {healed} HP on a native tick");
                    last = healed;
                }
            }
            finally
            {
                ledger = oldLedger;
                currentMastery = oldMastery;
                player.Myself.Invulnerable = invulnerable;
                if (teachForTrial) known.Remove(spell);
                Array.Copy(originalStatus, player.StatusEffects, originalStatus.Length);
                for (int i = 0; i < originalStatus.Length; i++)
                    if (originalStatus[i] != null) originalStatus[i].Duration = durations[i];
                player.CurrentHP = priorHP;
                player.CurrentMana = priorMana;
                UnityEngine.Random.state = savedRandom;
                File.Delete(scratch);
                File.Delete(scratch + ".lock");
                File.Delete(scratch + ".xp");
                File.Delete(scratch + ".xp.lock");
            }
        }
        private void VerifyPoisonAndFawnRebirth(Stats player, bool relog)
        {
            var spells = SpellConstellations.CatalogForClass(player.CharacterClass);
            var poison = spells.First(spell => spell.SpellName == "Weak Poison");
            var fawn = spells.First(spell => spell.SpellName == "Summon Cursed Fawn");
            string poisonKey = MasteryKey(poison), fawnKey = MasteryKey(fawn);
            string path = PaladinFixtureOutput + ".poison-fawn-relog";
            var original = currentMastery;
            var known = player.Myself.MySpells.KnownSpells;
            var temporarySpells = new[] { poison, fawn }.Where(spell => !known.Any(entry => MasteryKey(entry) == MasteryKey(spell))).ToArray();
            try
            {
                foreach (var spell in temporarySpells) known.Add(spell);
                if (!relog)
                {
                    var records = new List<string> { "AscendantRealms spell mastery v15", "0\t0\t0" };
                    foreach (string key in new[] { poisonKey, fawnKey }) records.Add($"{key}\t114015000\t0\t0\t0\t0\t0\t0");
                    File.WriteAllLines(path, records);
                }
                currentMastery = new SpellMasteryBook(path);
                if (!relog)
                {
                    RequirePaladinTest(ReadyForSkillRebirth(player), "The ErenTest Druid was ready to rebirth out of combat");
                    int scrolls = RebirthScrollCount(GameData.PlayerInv);
                    foreach (var spell in new[] { poison, fawn })
                    {
                        string key = MasteryKey(spell);
                        RequirePaladinTest(MasteryLevel(key) == 47 && currentMastery.ExperienceToNextLevel(key, 49) == 30660000,
                            $"{spell.SpellName} carried all 114,015 XP from old level 45 to new level 47");
                        currentMastery.Award(key, 30655);
                        AddMasteryExperience(player.Myself, key);
                        RequirePaladinTest(MasteryLevel(key) == 50, $"{spell.SpellName} reached level 50 with one standard mastery credit after staging it 5 XP short");
                        RequirePaladinTest(RebirthSkill(player, key, 0, out string message), message);
                    }
                    RequirePaladinTest(RebirthScrollCount(GameData.PlayerInv) == scrolls, "Neither level-50 rebirth spent a scroll");
                }
                RequirePaladinTest(new[] { poisonKey, fawnKey }.All(key => MasteryLevel(key) == 1
                    && currentMastery.SkillRebirths(key) == 1 && currentMastery.RunPower(key) == 0),
                    "Both rebirths are recorded at level 1 with fresh current-run mastery");
                RequirePaladinTest(MasteryEffects(poison, false, -1, -1).Item2
                    && MasteryBonus(MasteryPower(poisonKey), healing: false, periodic: true) == 37.5f,
                    "Weak Poison kept +37.5 flat damage per tick before multipliers (50% of +75)");
                RequirePaladinTest(IsNativeSummon(fawn) && MasteryBonus(MasteryPower(fawnKey), healing: false, periodic: false, summon: true) == 75
                    && ScaleOwnedCompanionHit(100, MasteryPower(fawnKey), false, 0, player)
                        == Scale(175, RebirthBonuses.DamagePercent(player)),
                    "Cursed Fawn kept the full +75 flat damage, added before damage multipliers");
                var (current, permanent) = currentMastery.SummonStatBonuses(fawnKey);
                RequirePaladinTest(current == 0 && permanent == 10 && currentMastery.OriginalSummonRank(fawnKey).HasValue
                    && SummonMasteryStat(1500, 1000, current, permanent) == 1600,
                    "Cursed Fawn kept +10% of the original HP, armor and resistance baseline, separate from flat damage");
            }
            finally
            {
                foreach (var spell in temporarySpells) known.Remove(spell);
                currentMastery = original;
                masteryCreditWindows.Clear();
            }
        }

        private void VerifyHealingPower(Stats player)
        {
            var atlas = worldroot.CurrentAtlas;
            var totals = (int[])AccessTools.Field(typeof(GrandAtlas), "passiveTotals").GetValue(atlas);
            var initial = (int[])totals.Clone();
            try
            {
                float baseline = WorldrootGameplay.SpellHealingPercent(player, 0);
                totals[(int)AtlasStat.SpellDamage] += 30;
                RequirePaladinTest(Math.Abs(WorldrootGameplay.SpellHealingPercent(player, 0) - baseline - 10) < .001f,
                    "+30 general spell power contributed exactly +10 percentage points to healing");
                totals[(int)AtlasStat.Healing] += 15;
                float healing = WorldrootGameplay.SpellHealingPercent(player, 0);
                RequirePaladinTest(Math.Abs(healing - baseline - 25) < .001f,
                    "+15 dedicated healing stacked at full value with one-third spell power");
                int direct = SpellHealingValue(100, 10, 0, player, false);
                int tick = SpellHealingValue(100, 10, 0, player, true);
                foreach (string stat in new[] { "PhysicalDamage", "PeriodicDamage", "PoisonDamage", "FireDamage", "MeleeDamage" })
                    if (Enum.TryParse(stat, out AtlasStat damage)) totals[(int)damage] += 100;
                RequirePaladinTest(WorldrootGameplay.SpellHealingPercent(player, 0) == healing
                    && SpellHealingValue(100, 10, 0, player, false) == direct
                    && SpellHealingValue(100, 10, 0, player, true) == tick,
                    $"Damage-only bonuses changed neither the direct heal ({direct}) nor the periodic heal ({tick})");
            }
            finally { Array.Copy(initial, totals, totals.Length); }
        }

        private void VerifyFasterCurveRebirth(Stats player)
        {
            RequirePaladinTest(ReadyForSkillRebirth(player), "The ErenTest Druid was ready to rebirth out of combat");
            var spells = LearnedSpells();
            var spell = spells.FirstOrDefault(entry => entry.SpellName == "Magic Bolt")
                ?? spells.First(IsDamageSpell);
            string key = MasteryKey(spell);
            string path = PaladinFixtureOutput + ".faster-curve-rebirth";
            var original = currentMastery;
            try
            {
                const int oldLevel45Experience = 114015000;
                const int newLevel50Experience = 144675000;
                File.WriteAllLines(path, new[] { "AscendantRealms spell mastery v15", "0\t0\t0",
                    $"{key}\t{oldLevel45Experience}\t0\t0\t0\t0\t0\t0" });
                currentMastery = new SpellMasteryBook(path);
                RequirePaladinTest(currentMastery.ExperienceToNextLevel(key, 49) == newLevel50Experience - oldLevel45Experience
                    && currentMastery.Progress(key).Level == 47,
                    $"{spell.SpellName} kept all 114,015 XP from old level 45 and loaded at new level 47");
                int scrolls = RebirthScrollCount(GameData.PlayerInv);
                currentMastery.Award(key, 30655);
                RequirePaladinTest(currentMastery.Progress(key).Level == 49
                    && currentMastery.ExperienceToNextLevel(key, 49) == 5000,
                    "Level 49 was 5 XP short of the new 144,675 XP threshold");
                AddMasteryExperience(player.Myself, key);
                RequirePaladinTest(currentMastery.Progress(key).Level == 50, "A standard mastery credit advanced the spell to 50");
                int runPower = currentMastery.RunPower(key);
                RequirePaladinTest(RebirthSkill(player, key, 0, out string message), "Atlas skill rebirth succeeded: " + message);
                var reloaded = new SpellMasteryBook(path);
                RequirePaladinTest(reloaded.Progress(key).Level == 1 && reloaded.SkillRebirths(key) == 1
                    && reloaded.BankedPower(key) == runPower * .5f && RebirthScrollCount(GameData.PlayerInv) == scrolls,
                    $"Rebirth persisted at level 1 with {reloaded.BankedPower(key):0.##} banked power and no scroll spent");
            }
            finally
            {
                currentMastery = original;
                masteryCreditWindows.Clear();
                File.Delete(path);
                File.Delete(path + ".lock");
            }
        }

        private IEnumerable<object> VerifyCadenceInCombat(Stats player, Character enemy, Vector3 position)
        {
            var owner = player.Myself;
            owner.Invulnerable = true;
            owner.Alive = true;
            var catalog = SpellConstellations.CatalogForClass(player.CharacterClass);
            var direct = catalog.First(spell => spell.SpellName == "Magic Bolt");
            var poison = catalog.First(spell => spell.SpellName == "Weak Poison");
            var healing = catalog.First(spell => spell.SpellName == "Minor Healing");
            var book = new SpellMasteryBook(PaladinFixtureOutput + ".live-cadence");
            var previous = currentMastery;
            currentMastery = book;
            masteryCreditWindows.Clear();
            try
            {
                int Xp(string key) => -book.ExperienceToNextLevel(key, 0);
                void Resolve(Spell spell, Stats target)
                {
                    var vessel = UnityEngine.Object.Instantiate(GameData.EffectDB.ParticleFXVessel).GetComponent<SpellVessel>();
                    vessel.CreateSpellChargeEffect(spell, target.transform, target, owner.MySpells, 60f, false, false, 1f);
                    try { AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell").Invoke(vessel, null); }
                    finally { UnityEngine.Object.Destroy(vessel.gameObject); }
                }

                int directStart = Xp(MasteryKey(direct));
                owner.transform.position = position;
                Resolve(direct, enemy.MyStats);
                int directXp = Xp(MasteryKey(direct)) - directStart;
                RequirePaladinTest(directXp == EventExperience(owner, MasteryKey(direct), 1), "A live Magic Bolt awarded its full direct-hit budget");
                Resolve(direct, enemy.MyStats);
                RequirePaladinTest(Xp(MasteryKey(direct)) == directStart + directXp, "Repeated direct hits before the next window added no XP");

                int poisonStart = Xp(MasteryKey(poison));
                Resolve(poison, enemy.MyStats);
                for (int i = 0; i < 3; i++) enemy.MyStats.TickEffects(false);
                int poisonXp = Xp(MasteryKey(poison)) - poisonStart;
                RequirePaladinTest(poisonXp == EventExperience(owner, MasteryKey(poison), 1), "Native Weak Poison ticks shared one credit when processed together");
                foreach (var effect in enemy.MyStats.StatusEffects)
                    if (effect?.Effect != null && effect.Owner == owner && effect.Effect.TargetDamage > 0) effect.Duration = 0f;

                int healStart = Xp(MasteryKey(healing));
                player.CurrentHP = player.CurrentMaxHP;
                Resolve(healing, player);
                RequirePaladinTest(Xp(MasteryKey(healing)) == healStart, "Minor Healing earned no XP for overhealing");
                player.CurrentHP -= 25;
                Resolve(healing, player);
                RequirePaladinTest(Xp(MasteryKey(healing)) - healStart == EventExperience(owner, MasteryKey(healing), 1),
                    "Minor Healing earned its full budget after restoring HP");

                string canopy = AbilityKey(11, 19);
                int canopyStart = Xp(canopy);
                ReleaseKeystone(player, 11, 19, 10, 0, enemy, owner, null);
                float deadline = Time.time + 4f;
                while (Time.time < deadline)
                {
                    owner.transform.position = position;
                    yield return null;
                }
                RequirePaladinTest(Xp(canopy) - canopyStart == EventExperience(owner, canopy, 1),
                    "Both live Canopy Volley waves shared one XP budget");
            }
            finally
            {
                currentMastery = previous;
                masteryCreditWindows.Clear();
            }
        }

        private IEnumerable<object> VerifyMasteryRates(Stats player)
        {
            var profile = HeroicProgression.Connect(out string status);
            RequirePaladinTest(profile != null && profile.EnsureProfile(player), $"Loaded the isolated Heroic profile ({status})");
            int originalTier = profile.Difficulty;
            var catalog = SpellConstellations.CatalogForClass(player.CharacterClass);
            var cases = new[]
            {
                ("Magic Bolt", MasteryKey(catalog.First(spell => spell.SpellName == "Magic Bolt"))),
                ("Weak Poison", MasteryKey(catalog.First(spell => spell.SpellName == "Weak Poison"))),
                ("Endless Blight", AbilityKey(3, 18)), ("Thunder Crown", AbilityKey(1, 19)),
                ("Bramble Arrowstorm", AbilityKey(3, 19)), ("Stonebreak Geyser", AbilityKey(14, 19)),
                ("Syzygy", PaladinKey(PaladinArt.Syzygy)), ("Stormbloom Sprite", AbilityKey(18, 19)),
                ("Cosmic Balance", CosmicBalanceMasteryKey), ("Living Spring", AbilityKey(0, 19)),
                ("Dawnseal", PaladinKey(PaladinArt.Dawnseal)),
                ("Minor Healing", MasteryKey(catalog.First(spell => spell.SpellName == "Minor Healing")))
            };
            foreach (int tier in Enumerable.Range(0, 11))
            {
                if (profile.Difficulty != tier)
                    RequirePaladinTest(profile.ChangeTier(player, tier), $"Selected Heroic Tier {tier}");
                float deadline = Time.realtimeSinceStartup + 6f;
                while (HeroicRewards.ActiveTier != tier && Time.realtimeSinceStartup < deadline) yield return null;
                RequirePaladinTest(HeroicRewards.ActiveTier == tier, $"Heroic Tier {tier} was active");
                string path = PaladinFixtureOutput + ".cadence-" + tier;
                var scratch = new SpellMasteryBook(path);
                var previous = currentMastery;
                currentMastery = scratch;
                masteryCreditWindows.Clear();
                try
                {
                    foreach (var (name, key) in cases)
                    {
                        var cadence = GetMasteryCadence(key, player);
                        int budget = MasteryWindowBudget(player.Myself, cadence);
                        int level = scratch.Progress(key).Level;
                        int before = scratch.ExperienceToNextLevel(key, level);
                        AddMasteryExperience(player.Myself, key);
                        int first = before - scratch.ExperienceToNextLevel(key, level);
                        RequirePaladinTest(first > 0 && first <= budget, $"{name} at Tier {tier}: {first / 1000d:0.##} XP on success, {budget / 1000d:0.##} budget / {cadence.Seconds:0.##}s, {cadence.Credits} credits");
                        for (int i = 0; i < 10; i++) AddMasteryExperience(player.Myself, key);
                        RequirePaladinTest(before - scratch.ExperienceToNextLevel(key, level) == first,
                            $"{name} ignored ten simultaneous outcomes from extra targets");
                        const int count = 20;
                        int total = 0;
                        for (int cycle = 0; cycle < count; cycle++)
                        {
                            double now = cycle * (double)cadence.Seconds;
                            var window = new MasteryCreditWindow(now, cadence, budget);
                            for (int hit = 0; hit < cadence.Credits; hit++)
                            {
                                total += window.Claim(now + hit * .75d);
                                for (int extra = 0; extra < 10; extra++) total += window.Claim(now + hit * .75d);
                            }
                            if (!window.Expired(now + cadence.Seconds) || window.Claim(now + .1d) != 0)
                                throw new InvalidOperationException(name + " failed the cadence window check.");
                        }
                        double actualRate = total / ((double)count * cadence.Seconds * SpellMasteryBook.ExperiencePrecision) * 60d;
                        float rebirth = RebirthBonuses.XpMultiplier(player);
                        double aa = 1d + HeroicCombatCaps.MasteryExperienceBonus(player.Myself) / 100d;
                        double targetRate = 156d * (1d + tier / 5d) * aa * rebirth;
                        RequirePaladinTest(Math.Abs(actualRate - targetRate) < .1d,
                            $"{name} sustained-use simulation: {actualRate:0.0} XP/min at Tier {tier}");
                    }
                    scratch.Flush();
                    var reloaded = new SpellMasteryBook(path);
                    RequirePaladinTest(reloaded.Progress(PaladinKey(PaladinArt.Syzygy)).Level > 0,
                        "Paladin keystone mastery survived a save and reload");
                }
                finally
                {
                    currentMastery = previous;
                    if (File.Exists(path)) File.Delete(path);
                    if (File.Exists(path + ".lock")) File.Delete(path + ".lock");
                }
            }
            if (profile.Difficulty != originalTier) profile.ChangeTier(player, originalTier);
            masteryCreditWindows.Clear();
            RequirePaladinTest(SpellExperienceScrollAwards.SequenceEqual(new[] { 50, 250, 500, 1000, 5000, 10000 }),
                "Spell XP scroll amounts stayed at their printed values");
        }
    }
}
#endif
